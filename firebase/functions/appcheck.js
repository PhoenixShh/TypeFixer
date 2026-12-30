"use strict";

/** Extract the App Check token from a Cloud Functions/Express request. */
function headerToken(req) {
  const headers = (req && req.headers) || {};
  const raw = headers["x-firebase-appcheck"] || headers["X-Firebase-AppCheck"] || "";
  return typeof raw === "string" ? raw.trim() : "";
}

/**
 * Verify X-Firebase-AppCheck. `verifyToken` is injected so this module can be unit-tested
 * without Firebase Admin initialization.
 */
async function verifyAppCheck(req, verifyToken, required = true) {
  const token = headerToken(req);
  if (!token) {
    return required
      ? { ok: false, status: 401, code: "app_check_required" }
      : { ok: true, skipped: true };
  }
  try {
    const claims = await verifyToken(token);
    if (!claims) return { ok: false, status: 401, code: "app_check_invalid" };
    return { ok: true, claims };
  } catch (_) {
    return { ok: false, status: 401, code: "app_check_invalid" };
  }
}

module.exports = { headerToken, verifyAppCheck };
