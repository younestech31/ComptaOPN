import React, { useEffect, useRef, useState } from "react";
import { createRoot } from "react-dom/client";
import { request } from "./api.mjs";
import DesktopRenderer from "./DesktopRenderer.jsx";
import contract from "./generated/desktop-contract.json";
import "./shell.css";

function App() {
  const [session, setSession] = useState(null);
  const [snapshot, setSnapshot] = useState(null);
  const [drafts, setDrafts] = useState({});
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");
  const [showAudit, setShowAudit] = useState(false);
  const pending = useRef(false);
  const draftValues = useRef({});
  const revision = useRef(0);
  function accept(next) {
    revision.current = next.revision;
    draftValues.current = {};
    setDrafts({});
    setSnapshot(next);
  }
  function failure(e) {
    setError(e.message);
    if (e.status === 401) {
      setSnapshot(null);
      setSession((current) => ({ ...current, authenticated: false }));
      draftValues.current = {};
      setDrafts({});
    }
  }
  async function connect() {
    if (pending.current) return;
    pending.current = true;
    setBusy(true);
    setError("");
    try {
      const current = await request("/api/session");
      setSession(current);
      if (current.authenticated) accept(await request("/api/desktop/state"));
      else setSnapshot(null);
    } catch (e) {
      failure(e);
    } finally {
      pending.current = false;
      setBusy(false);
    }
  }
  useEffect(() => {
    connect();
  }, []);
  function change(name, value) {
    draftValues.current = { ...draftValues.current, [name]: value };
    setDrafts(draftValues.current);
  }
  async function transact(command = null, extra = {}) {
    if (pending.current) return;
    pending.current = true;
    setBusy(true);
    setError("");
    const inputs = { ...draftValues.current, ...extra };
    try {
      accept(
        await request("/api/desktop/action", {
          method: "POST",
          body: { revision: revision.current, inputs, command },
        }),
      );
    } catch (e) {
      failure(e);
    } finally {
      pending.current = false;
      setBusy(false);
    }
  }
  async function unlock(event) {
    event.preventDefault();
    if (pending.current) return;
    const form = event.currentTarget;
    const fields = new FormData(form);
    if (
      session.requiresSetup &&
      fields.get("passphrase") !== fields.get("confirmation")
    ) {
      setError("عبارتا المرور غير متطابقتين.");
      return;
    }
    pending.current = true;
    setBusy(true);
    setError("");
    try {
      await request("/api/session/unlock", {
        method: "POST",
        body: {
          passphrase: fields.get("passphrase"),
          setupToken: fields.get("setupToken") || null,
        },
      });
      form.reset();
      const current = await request("/api/session");
      setSession(current);
      if (!current.authenticated)
        throw new Error(
          "لم يحتفظ المتصفح بملف الجلسة. افتح المعاينة في تبويب مستقل وأعد المحاولة.",
        );
      accept(await request("/api/desktop/state"));
    } catch (e) {
      failure(e);
    } finally {
      pending.current = false;
      setBusy(false);
    }
  }
  async function logout() {
    if (pending.current) return;
    pending.current = true;
    setBusy(true);
    setError("");
    try {
      await request("/api/session/logout", { method: "POST" });
      setSnapshot(null);
      draftValues.current = {};
      setDrafts({});
      setSession(await request("/api/session"));
    } catch (e) {
      failure(e);
    } finally {
      pending.current = false;
      setBusy(false);
    }
  }
  return (
    <>
      <aside className="verification-banner" aria-label="حالة مطابقة Windows">
        <div>
          <strong>
            المطابقة مع Windows غير معتمدة بعد — لا تعتمد هذه النسخة للمراجعة
            النهائية.
          </strong>
          <p>
            التخطيط مستخرج من XAML والأوامر تستخدم ViewModel مشتركًا. لم تُنفّذ
            مقارنة تشغيلية أو بصرية ناجحة، ووظائف النسخ والاستعادة والطباعة غير
            مكتملة في الويب.
          </p>
        </div>
        <div className="shell-actions">
          <button onClick={() => setShowAudit(!showAudit)}>سجل المطابقة</button>
          <button disabled={busy} onClick={connect}>
            إعادة الاتصال
          </button>
          {session?.authenticated && (
            <button disabled={busy} onClick={logout}>
              تسجيل الخروج
            </button>
          )}
        </div>
      </aside>
      {showAudit && (
        <section className="parity-audit">
          <h2>الجرد ليس إثبات مطابقة</h2>
          <p>
            المصدر: <code dir="ltr">{contract.source}</code>
          </p>
          <ul>
            <li>
              {contract.inventory.commands.length} أمرًا مربوطًا بأزرار النافذة
              الرئيسية، و{contract.inventory.editableProperties.length} خاصية
              إدخال أو اختيار، و{contract.inventory.tables.length} جدولًا
              مستخرجة من المصدر.
            </li>
            <li>
              {
                contract.inventory.commands.filter(
                  (name) => name !== "PrintPromoterPaymentReportCommand",
                ).length
              }{" "}
              أمرًا يمرّ عبر أجسام أوامر C# نفسها؛ اختُبر جزء من هذا المسار في
              CI، وليس كل الأوامر أو مقارنة Windows.
            </li>
            <li>
              الطباعة الأصلية وإنشاء النسخ واستعادتها: غير مطابقة بعد، ولا تُعرض
              كوظائف ناجحة.
            </li>
            <li>
              نجح بناء C# واختبارات HTTP الثلاثة والتخزين المشفّر وإعادة إنشاء
              المضيف في CI على Windows وLinux. هذا ليس إثبات مطابقة شاملة.
            </li>
            <li>
              المقارنة مع Windows للحقول والاختيارات والأخطاء والأرصدة والتقارير
              ولقطات الشاشة: لم تنجح بعد ولم تُعتمد.
            </li>
          </ul>
          <p>
            قد تختلف الخطوط وأدوات التاريخ والاختيار بين المتصفح وWPF. التنبيه
            خارج إطار التطبيق، ولا يغيّر نصوص XAML الأصلية.
          </p>
        </section>
      )}
      {error && (
        <div className="connection-error" role="alert">
          <strong>تعذر إتمام الاتصال أو الطلب</strong>
          <p>{error}</p>
          <p>
            لم يُعلن نجاح أي عملية. إذا انقطع الاتصال بعد إرسال أمر، أعد قراءة
            الحالة قبل تكراره.
          </p>
        </div>
      )}
      {!session && !busy && (
        <section className="setup-message">
          <h1>خادم C# غير متاح</h1>
          <p>
            لا توجد واجهة مالية تعمل ببيانات محاكاة بديلة. شغّل الخلفية الفعلية
            قبل اختبار الوظائف.
          </p>
          <code dir="ltr">
            bash scripts/install-dotnet.sh
            <br />
            bash scripts/run-web.sh
          </code>
        </section>
      )}
      {session && !session.authenticated && (
        <section className="password-window">
          <h1>قاعدة البيانات المحلية المشفّرة</h1>
          <p>
            {session.requiresSetup
              ? "هذه أول مرة. أنشئ عبارة مرور قوية لا تقل عن 12 محرفًا، واحتفظ بها في مكان آمن."
              : "أدخل عبارة المرور لفتح قاعدة البيانات المشفّرة الموجودة على هذا الخادم."}
          </p>
          <form onSubmit={unlock}>
            <label>
              عبارة المرور
              <input
                name="passphrase"
                type="password"
                minLength={12}
                maxLength={1024}
                required
                autoComplete={
                  session.requiresSetup ? "new-password" : "current-password"
                }
                disabled={busy}
              />
            </label>
            {session.requiresSetup && (
              <>
                <label>
                  تأكيد عبارة المرور
                  <input
                    name="confirmation"
                    type="password"
                    required
                    minLength={12}
                    maxLength={1024}
                    autoComplete="new-password"
                    disabled={busy}
                  />
                </label>
                <label>
                  رمز تهيئة الويب من ملف local-data/web/setup-token
                  <input
                    name="setupToken"
                    type="password"
                    required
                    maxLength={256}
                    autoComplete="off"
                    disabled={busy}
                  />
                </label>
              </>
            )}
            <p>
              لا تُحفَظ عبارة المرور في ملف إعدادات. ستحتاج إلى إدخالها عند كل
              تشغيل. استخدم قاعدة اختبار وبيانات اصطناعية فقط.
            </p>
            <div className="password-actions">
              <button
                type="button"
                disabled
                title="الاستعادة لم تُربط بالويب بعد"
              >
                استعادة نسخة احتياطية — غير متاحة
              </button>
              <button type="submit" disabled={busy}>
                {busy ? "جارٍ فتح القاعدة…" : "متابعة"}
              </button>
            </div>
          </form>
        </section>
      )}
      {busy && !snapshot && (
        <p className="loading" role="status">
          جارٍ الاتصال بالخدمات الأصلية…
        </p>
      )}
      {snapshot && (
        <DesktopRenderer
          snapshot={snapshot}
          drafts={drafts}
          busy={busy || !!error}
          change={change}
          select={(name, value) => transact(null, { [name]: value })}
          execute={(command) => transact(command)}
        />
      )}
    </>
  );
}
createRoot(document.getElementById("root")).render(<App />);
