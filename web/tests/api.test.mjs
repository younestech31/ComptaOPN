import test from "node:test";
import assert from "node:assert/strict";
import { request, formatCentimes, normalizeAmount } from "../src/api.mjs";

test("money formatting never passes integer centimes through floating point", () => {
  assert.match(formatCentimes("900719925474099112"), /,12$/);
  assert.match(formatCentimes("-1"), /^−0,01$/);
  assert.match(formatCentimes("10025"), /100,25$/);
  assert.equal(normalizeAmount("100,25"), "100.25");
  for (const value of ["0", "-1", "1.001", "1e3", "NaN", "1 000.00"])
    assert.throws(() => normalizeAmount(value));
});

test("transport uses relative same-origin URLs and CSRF header; no silent mock fallback", async (t) => {
  t.mock.method(globalThis, "fetch", async (path, options) => {
    assert.equal(path, "/api/ledgers/OPN");
    assert.equal(options.credentials, "same-origin");
    assert.equal(options.headers["X-ComptaOPN"], "1");
    assert.equal(JSON.parse(options.body).amountInDinars, "100.25");
    return new Response(JSON.stringify({ status: "PendingEvidence" }), {
      status: 200,
    });
  });
  assert.deepEqual(
    await request("/api/ledgers/OPN", {
      method: "POST",
      body: { amountInDinars: "100.25" },
    }),
    { status: "PendingEvidence" },
  );
  await assert.rejects(request("http://localhost:5080/api/files"));
});

test("server and network errors are surfaced instead of inventing successful saves", async (t) => {
  const mock = t.mock.method(
    globalThis,
    "fetch",
    async () =>
      new Response(JSON.stringify({ message: "Rejected" }), { status: 409 }),
  );
  await assert.rejects(
    request("/api/files"),
    (error) => error.status === 409 && error.message === "Rejected",
  );
  mock.mock.mockImplementation(async () => {
    throw new Error("offline");
  });
  await assert.rejects(request("/api/files"), (error) => error.status === 0);
  mock.mock.mockImplementation(
    async () => new Response("<html>not an API</html>"),
  );
  await assert.rejects(request("/api/files"));
});
