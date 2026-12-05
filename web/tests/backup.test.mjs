import test from "node:test";
import assert from "node:assert/strict";
import { createHash } from "node:crypto";
import { receiveEncryptedBackup, maximumBackupBytes } from "../src/backup.mjs";

// Transport corruption fixtures only; financial/storage acceptance uses real C# + SQLCipher tests.
const bytes = new TextEncoder().encode(
  "synthetic transport bytes, not a database",
);
const hash = createHash("sha256").update(bytes).digest("hex");
const filename =
  "ComptaOPN-backup-20261205-140000-00000000000000000000000000000001.db";
function response({ body = bytes, status = 200, headers = {} } = {}) {
  return new Response(body, {
    status,
    headers: {
      "Content-Type": "application/octet-stream",
      "Content-Length": String(bytes.length),
      "Content-Disposition": `attachment; filename=${filename}`,
      "X-ComptaOPN-Backup-Sha256": hash,
      ...headers,
    },
  });
}

test("backup transport uses same-origin POST and checks every byte before returning a file", async (t) => {
  const fetch = t.mock.method(globalThis, "fetch", async (path, options) => {
    assert.equal(path, "/api/backups/download");
    assert.equal(options.method, "POST");
    assert.equal(options.credentials, "same-origin");
    assert.equal(options.cache, "no-store");
    assert.equal(options.headers["X-ComptaOPN"], "1");
    return response();
  });
  const file = await receiveEncryptedBackup();
  assert.equal(file.filename, filename);
  assert.equal(file.sha256, hash.toUpperCase());
  assert.equal(file.sizeBytes, bytes.length);
  assert.deepEqual(new Uint8Array(await file.blob.arrayBuffer()), bytes);
  assert.equal(fetch.mock.callCount(), 1);
});

test("backup transport rejects corruption, truncation, oversize, invalid names and missing metadata", async (t) => {
  const fixtures = [
    { headers: { "X-ComptaOPN-Backup-Sha256": "0".repeat(64) } },
    { headers: { "X-ComptaOPN-Backup-Sha256": "" } },
    { headers: { "Content-Length": String(bytes.length + 1) } },
    { headers: { "Content-Length": String(bytes.length - 1) } },
    { headers: { "Content-Length": String(maximumBackupBytes + 1) } },
    { headers: { "Content-Length": "" } },
    { headers: { "Content-Length": "3e1" } },
    { headers: { "Content-Type": "text/html" } },
    {
      headers: {
        "Content-Disposition": "attachment; filename=../../office.db",
      },
    },
  ];
  const mock = t.mock.method(globalThis, "fetch", async () => response());
  for (const fixture of fixtures) {
    mock.mock.mockImplementation(async () => response(fixture));
    await assert.rejects(
      receiveEncryptedBackup(),
      (error) => error.name === "Error" && !!error.message,
    );
  }
});

test("backup transport never offers a file after login rejection, network loss or stream failure", async (t) => {
  const mock = t.mock.method(globalThis, "fetch", async () =>
    response({ status: 401, body: JSON.stringify({ message: "Locked" }) }),
  );
  await assert.rejects(
    receiveEncryptedBackup(),
    (error) => error.status === 401 && error.message === "Locked",
  );
  mock.mock.mockImplementation(async () => {
    throw new Error("offline");
  });
  await assert.rejects(receiveEncryptedBackup());
  mock.mock.mockImplementation(async () =>
    response({
      body: new ReadableStream({
        start(controller) {
          controller.error(new Error("interrupted"));
        },
      }),
    }),
  );
  await assert.rejects(receiveEncryptedBackup());
});
