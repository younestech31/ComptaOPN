export class ApiError extends Error {
  constructor(message, status = 0) {
    super(message);
    this.status = status;
  }
}
export async function request(path, { method = "GET", body } = {}) {
  if (!path.startsWith("/api/"))
    throw new Error("Only relative API paths are allowed.");
  let response;
  try {
    response = await fetch(path, {
      method,
      credentials: "same-origin",
      cache: "no-store",
      headers: {
        ...(body !== undefined ? { "Content-Type": "application/json" } : {}),
        ...(method !== "GET" ? { "X-ComptaOPN": "1" } : {}),
      },
      ...(body !== undefined ? { body: JSON.stringify(body) } : {}),
    });
  } catch {
    throw new ApiError(
      "تعذر الاتصال بخادم C#. تحقق من الاتصال، وحدّث العرض قبل إعادة إرسال أي عملية.",
    );
  }
  if (response.status === 204) return null;
  const data = await response.json().catch(() => null);
  if (!response.ok)
    throw new ApiError(
      data?.message ||
        (response.status === 429
          ? "محاولات كثيرة. انتظر دقيقة ثم حاول مجددًا."
          : "تعذر إتمام الطلب. حدّث العرض للتحقق قبل إعادة المحاولة."),
      response.status,
    );
  if (!data)
    throw new ApiError(
      "أعاد الخادم استجابة غير متوقعة. لا يمكن عرض بيانات بديلة.",
    );
  return data;
}
export function formatCentimes(value) {
  const cents = BigInt(value);
  const absolute = cents < 0n ? -cents : cents;
  const dinars = new Intl.NumberFormat("fr-DZ").format(absolute / 100n);
  return `${cents < 0n ? "−" : ""}${dinars},${String(absolute % 100n).padStart(2, "0")}`;
}
export function normalizeAmount(value) {
  const text = value.trim().replace(",", ".");
  if (!/^\d{1,14}(\.\d{1,2})?$/.test(text) || !/[1-9]/.test(text))
    throw new Error(
      "أدخل مبلغًا موجبًا بمنزلتين عشريتين كحد أقصى، دون فواصل آلاف.",
    );
  return text;
}
