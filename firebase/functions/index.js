"use strict";

const { onRequest } = require("firebase-functions/v2/https");
const { defineSecret } = require("firebase-functions/params");
const { initializeApp } = require("firebase-admin/app");
const { getAuth } = require("firebase-admin/auth");
const { getAppCheck } = require("firebase-admin/app-check");
const { getFirestore } = require("firebase-admin/firestore");
const { GoogleGenAI } = require("@google/genai");
const { verifyAppCheck } = require("./appcheck");

initializeApp();

const geminiKey = defineSecret("GEMINI_API_KEY");
const PROVIDER = (process.env.AI_PROVIDER || "gemini").toLowerCase();
const MODEL = process.env.AI_MODEL || "gemini-3.5-flash-lite";
const REGION = process.env.AI_REGION || "us-central1";
const VERTEX_LOCATION = process.env.VERTEX_LOCATION || REGION;
const DAILY_QUOTA = Math.max(1, Number.parseInt(process.env.AI_DAILY_QUOTA || "80", 10) || 80);
const GLOBAL_DAILY_QUOTA = Math.max(1, Number.parseInt(process.env.AI_GLOBAL_DAILY_QUOTA || "500", 10) || 500);
const MAX_INPUT = 8000;
const MAX_BODY_BYTES = 64 * 1024;
// App Check is required by default. Only set REQUIRE_APP_CHECK=false for a deliberate
// temporary compatibility window while older desktop clients are being upgraded.
const REQUIRE_APP_CHECK = String(process.env.REQUIRE_APP_CHECK || "true").toLowerCase() !== "false";

const TASKS = new Set(["translate", "clean_ocr", "rewrite", "summarize"]);
const TONES = new Set(["clear", "formal", "concise"]);
const LANGUAGES = {
  fa: "Persian (Farsi)",
  en: "English",
  ar: "Arabic",
  ru: "Russian",
  de: "German",
  fr: "French",
  es: "Spanish",
  tr: "Turkish",
  zh: "Simplified Chinese",
};

let aiClient = null;

function projectId() {
  const env = process.env.GCLOUD_PROJECT || process.env.GOOGLE_CLOUD_PROJECT || process.env.PROJECT_ID;
  if (env) return env;
  try {
    const config = JSON.parse(process.env.FIREBASE_CONFIG || "{}");
    return config.projectId || undefined;
  } catch (_) {
    return undefined;
  }
}

function getAi() {
  if (aiClient) return aiClient;
  if (PROVIDER === "vertex") {
    aiClient = new GoogleGenAI({ vertexai: true, project: projectId(), location: VERTEX_LOCATION });
  } else {
    aiClient = new GoogleGenAI({ apiKey: geminiKey.value() });
  }
  return aiClient;
}

function languageName(code) {
  const clean = String(code || "").trim();
  return LANGUAGES[clean.toLowerCase()] || clean || "the target language";
}

function buildPrompt(task, text, targetLanguage, tone) {
  if (task === "translate") {
    return {
      system:
        `You are a precise professional translator. Translate the user's text into ${languageName(targetLanguage)}. ` +
        "Preserve meaning, tone, line breaks, numbers, and formatting. Output only the translation, with no explanations, quotes, or notes.",
      user: text,
    };
  }
  if (task === "clean_ocr") {
    return {
      system:
        "You are an OCR post-processor. Correct recognition errors, broken words, spacing and punctuation in the user's OCR text " +
        "while preserving the original language or languages, line breaks, numbers, and meaning. " +
        "Never translate, summarize, or add content. Output only the corrected text.",
      user: text,
    };
  }
  if (task === "rewrite") {
    const style =
      tone === "formal" ? "more formal and professional" : tone === "concise" ? "more concise and direct" : "clearer, smoother and more natural";
    return {
      system:
        `Rewrite the user's text in its original language so it is ${style}. Preserve all facts and meaning. ` +
        "Output only the rewritten text.",
      user: text,
    };
  }
  return {
    system:
      "Summarize the user's text in its original language in a few concise sentences or short bullet points. " +
      "Output only the summary.",
    user: text,
  };
}

function extractText(response) {
  if (!response) return "";
  if (typeof response.text === "string" && response.text.trim()) return response.text;
  const candidates = response.candidates || [];
  for (const candidate of candidates) {
    const parts = (candidate && candidate.content && candidate.content.parts) || [];
    const text = parts.map((p) => (p && typeof p.text === "string" ? p.text : "")).join("");
    if (text.trim()) return text;
  }
  return "";
}

async function consumeQuota(db, uid) {
  const day = new Date().toISOString().slice(0, 10);
  const userRef = db.doc(`users/${uid}/aiQuota/${day}`);
  const globalRef = db.doc(`system/aiQuota/${day}`);
  return db.runTransaction(async (tx) => {
    const userSnap = await tx.get(userRef);
    const globalSnap = await tx.get(globalRef);
    const count = userSnap.exists ? Number(userSnap.data().count || 0) : 0;
    const globalCount = globalSnap.exists ? Number(globalSnap.data().count || 0) : 0;
    if (count >= DAILY_QUOTA) return { allowed: false, reason: "user" };
    if (globalCount >= GLOBAL_DAILY_QUOTA) return { allowed: false, reason: "global" };
    const now = new Date().toISOString();
    tx.set(userRef, { count: count + 1, updatedAt: now }, { merge: true });
    tx.set(globalRef, { count: globalCount + 1, updatedAt: now }, { merge: true });
    return { allowed: true };
  });
}

async function handler(req, res) {
  res.set("Cache-Control", "no-store");
  res.set("X-Content-Type-Options", "nosniff");
  if (req.method !== "POST") {
    res.status(405).json({ error: { code: "method_not_allowed", message: "POST required." } });
    return;
  }
  const declared = Number.parseInt(String(req.headers["content-length"] || "0"), 10);
  if ((req.rawBody && req.rawBody.length > MAX_BODY_BYTES) || declared > MAX_BODY_BYTES) {
    res.status(413).json({ error: { code: "payload_too_large", message: "Request is too large." } });
    return;
  }

  const header = req.headers.authorization || req.headers.Authorization || "";
  if (typeof header !== "string" || !header.startsWith("Bearer ")) {
    res.status(401).json({ error: { code: "unauthenticated", message: "Authentication required." } });
    return;
  }
  const idToken = header.slice(7).trim();
  let decoded;
  try {
    decoded = await getAuth().verifyIdToken(idToken, true);
  } catch (_) {
    res.status(401).json({ error: { code: "unauthenticated", message: "Invalid session." } });
    return;
  }
  if (!decoded || !decoded.uid) {
    res.status(401).json({ error: { code: "unauthenticated", message: "Invalid session." } });
    return;
  }
  if (decoded.email_verified !== true) {
    res.status(403).json({ error: { code: "email_not_verified", message: "A verified Google account is required." } });
    return;
  }

  const appCheck = await verifyAppCheck(req, (token) => getAppCheck().verifyToken(token), REQUIRE_APP_CHECK);
  if (!appCheck.ok) {
    res.status(appCheck.status).json({
      error: {
        code: appCheck.code,
        message: appCheck.code === "app_check_required"
          ? "Firebase App Check token is required."
          : "Firebase App Check token is invalid.",
      },
    });
    return;
  }

  const body = req.body && typeof req.body === "object" ? req.body : {};
  const task = typeof body.task === "string" ? body.task.trim() : "";
  const text = typeof body.text === "string" ? body.text.trim() : "";
  if (!TASKS.has(task) || !text || text.length > MAX_INPUT) {
    res.status(400).json({ error: { code: "invalid_input", message: "Invalid task or text length." } });
    return;
  }
  let targetLanguage = "";
  if (task === "translate") {
    targetLanguage = typeof body.targetLanguage === "string" ? body.targetLanguage.trim() : "";
    if (!/^[a-z]{2,3}$/.test(targetLanguage)) {
      res.status(400).json({ error: { code: "invalid_input", message: "Invalid target language." } });
      return;
    }
  }
  const tone = task === "rewrite" && typeof body.tone === "string" && TONES.has(body.tone) ? body.tone : "clear";

  try {
    const quota = await consumeQuota(getFirestore(), decoded.uid);
    if (!quota.allowed) {
      res.status(429).json({ error: { code: "quota_exceeded", message: "Daily AI quota reached." } });
      return;
    }
  } catch (_) {
    console.error("typefixerAi quota check failed");
    res.status(503).json({ error: { code: "unavailable", message: "Service temporarily unavailable." } });
    return;
  }

  const prompt = buildPrompt(task, text, targetLanguage, tone);
  try {
    const ai = getAi();
    const response = await ai.models.generateContent({
      model: MODEL,
      contents: prompt.user,
      config: { systemInstruction: prompt.system, temperature: 0.2 },
    });
    const output = extractText(response).trim();
    if (!output) {
      res.status(502).json({ error: { code: "provider_error", message: "The AI provider returned no text." } });
      return;
    }
    const usedModel = (response && response.modelVersion) || MODEL;
    res.status(200).json({ text: output, model: usedModel });
  } catch (err) {
    const status = err && (err.status || err.code);
    console.error("typefixerAi provider error", typeof status === "number" ? status : "unknown");
    if (status === 429) {
      res.status(429).json({ error: { code: "quota_exceeded", message: "AI provider quota reached." } });
    } else {
      res.status(502).json({ error: { code: "provider_error", message: "The AI provider failed." } });
    }
  }
}

const baseOptions = {
  region: REGION,
  timeoutSeconds: 60,
  memory: "256MiB",
  maxInstances: 10,
};

// AI_PROVIDER is evaluated at deploy time: gemini attaches the GEMINI_API_KEY secret;
// vertex uses the function service account (enable Vertex AI API + roles/aiplatform.user).
exports.typefixerAi =
  PROVIDER === "vertex" ? onRequest(baseOptions, handler) : onRequest({ ...baseOptions, secrets: [geminiKey] }, handler);
