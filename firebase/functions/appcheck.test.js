"use strict";

const test = require("node:test");
const assert = require("node:assert/strict");
const { headerToken, verifyAppCheck } = require("./appcheck");

test("reads App Check header case-insensitively", () => {
  assert.equal(headerToken({ headers: { "x-firebase-appcheck": "  abc  " } }), "abc");
  assert.equal(headerToken({ headers: { "X-Firebase-AppCheck": "xyz" } }), "xyz");
  assert.equal(headerToken({ headers: {} }), "");
});

test("missing token is rejected when required", async () => {
  let called = false;
  const result = await verifyAppCheck({ headers: {} }, async () => { called = true; return {}; }, true);
  assert.deepEqual(result, { ok: false, status: 401, code: "app_check_required" });
  assert.equal(called, false);
});

test("missing token is allowed only when explicitly optional", async () => {
  const result = await verifyAppCheck({ headers: {} }, async () => ({}), false);
  assert.equal(result.ok, true);
  assert.equal(result.skipped, true);
});

test("invalid token is rejected with app_check_invalid", async () => {
  const result = await verifyAppCheck(
    { headers: { "x-firebase-appcheck": "bad-token" } },
    async () => { throw new Error("invalid"); },
    true);
  assert.deepEqual(result, { ok: false, status: 401, code: "app_check_invalid" });
});

test("valid token returns verified claims", async () => {
  let seen = "";
  const result = await verifyAppCheck(
    { headers: { "x-firebase-appcheck": "good-token" } },
    async (token) => { seen = token; return { app_id: "1:123:web:abc" }; },
    true);
  assert.equal(result.ok, true);
  assert.equal(seen, "good-token");
  assert.deepEqual(result.claims, { app_id: "1:123:web:abc" });
});
