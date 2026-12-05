import { ApiError } from "./api.mjs";

export const maximumBackupBytes = 64 * 1024 * 1024;

// Verify every received byte before offering a download. The hash detects corruption,
// not a compromised server. No passphrase or financial data is stored in localStorage.
export async function receiveEncryptedBackup() {
  if (!globalThis.crypto?.subtle)
    throw new ApiError(
      "التحقق من النسخة يتطلب اتصال HTTPS ومتصفحًا يدعم SHA-256.",
    );
  let response;
  try {
    response = await fetch("/api/backups/download", {
      method: "POST",
      credentials: "same-origin",
      cache: "no-store",
      headers: { "X-ComptaOPN": "1" },
    });
  } catch {
    throw new ApiError("تعذر الاتصال لإنشاء النسخة. لم يُعرض ملف للتنزيل.");
  }
  if (!response.ok) {
    const data = await response.json().catch(() => null);
    throw new ApiError(
      data?.message || "تعذر إنشاء النسخة المشفّرة.",
      response.status,
    );
  }
  const digest = response.headers.get("X-ComptaOPN-Backup-Sha256") || "";
  const lengthText = response.headers.get("Content-Length") || "";
  const length = Number(lengthText);
  const disposition = response.headers.get("Content-Disposition") || "";
  const filename =
    /^attachment; filename=(ComptaOPN-backup-\d{8}-\d{6}-[a-f0-9]{32}\.db)$/.exec(
      disposition,
    )?.[1];
  const reader = response.body?.getReader();
  try {
    if (
      !reader ||
      !/^[a-f0-9]{64}$/i.test(digest) ||
      !/^\d+$/.test(lengthText) ||
      !Number.isSafeInteger(length) ||
      length <= 0 ||
      length > maximumBackupBytes ||
      !filename ||
      response.headers.get("Content-Type") !== "application/octet-stream"
    )
      throw new ApiError(
        "بيانات تنزيل النسخة غير صالحة أو تتجاوز 64 MiB. لم يُعرض ملف للتنزيل.",
      );
    const chunks = [];
    let received = 0;
    while (true) {
      const { value, done } = await reader.read();
      if (done) break;
      received += value.byteLength;
      if (received > length || received > maximumBackupBytes)
        throw new ApiError("حجم النسخة لا يطابق الحجم المعلن. رُفض التنزيل.");
      chunks.push(value);
    }
    if (received !== length)
      throw new ApiError("انقطع تنزيل النسخة قبل اكتمالها. لم يُعرض ملف ناقص.");
    const blob = new Blob(chunks, { type: "application/octet-stream" });
    const hash = await crypto.subtle.digest(
      "SHA-256",
      await blob.arrayBuffer(),
    );
    const actual = Array.from(new Uint8Array(hash), (byte) =>
      byte.toString(16).padStart(2, "0"),
    ).join("");
    if (actual !== digest.toLowerCase())
      throw new ApiError(
        "بصمة SHA-256 لا تطابق النسخة المستلمة. رُفض التنزيل.",
      );
    return {
      blob,
      filename,
      sha256: actual.toUpperCase(),
      sizeBytes: received,
    };
  } catch (error) {
    if (error instanceof ApiError) throw error;
    throw new ApiError(
      "تعذر استلام النسخة والتحقق منها. لم يُعرض ملف للتنزيل.",
    );
  } finally {
    await reader?.cancel().catch(() => {});
    reader?.releaseLock();
  }
}
