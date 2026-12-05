import { test, expect } from "@playwright/test";

test("XAML renderer executes shared C# commands, preserves data on reload, and identifies native parity gaps", async ({
  page,
}) => {
  await page.setViewportSize({ width: 1360, height: 1000 });
  await page.goto("/");
  await expect(
    page.getByRole("heading", { name: "قاعدة البيانات المحلية المشفّرة" }),
  ).toBeVisible();
  await page
    .getByLabel("عبارة المرور", { exact: true })
    .fill("Synthetic-browser-test-passphrase-2026");
  await page
    .getByLabel("تأكيد عبارة المرور")
    .fill("Synthetic-browser-test-passphrase-2026");
  await page
    .getByLabel("رمز تهيئة الويب", { exact: false })
    .fill("synthetic-only-bootstrap-token-for-tests-00000001");
  await page.getByRole("button", { name: "متابعة", exact: true }).click();
  await expect(page.locator(".desktop-window")).toBeVisible();
  await expect(
    page.locator('[data-command="PrintPromoterPaymentReportCommand"]'),
  ).toBeDisabled();
  await expect(
    page.locator('[data-native-handler="CreateBackup_Click"]'),
  ).toBeDisabled();
  await expect(page.locator("[data-table]")).toHaveCount(25);
  await page
    .locator('[data-binding="NewFileReference"]')
    .fill("SYN-BROWSER-001");
  await page
    .locator('[data-binding="NewFileTitle"]')
    .fill("ملف اصطناعي لاختبار المتصفح");
  await page.locator('[data-binding="NewFileDate"]').fill("2026-12-05");
  await page.locator('[data-command="CreateFileCommand"]').click();
  await expect(
    page
      .locator('[data-table="FilesView"]')
      .getByRole("cell", { name: "SYN-BROWSER-001", exact: true }),
  ).toBeVisible();
  await page.locator('[data-binding="SdcAmountText"]').fill("100.25");
  await page
    .locator('[data-binding="SdcReference"]')
    .fill("SYN-BROWSER-RECEIPT");
  await page.locator('[data-binding="SdcDate"]').fill("2026-12-05");
  await page.locator('[data-command="RegisterSdcEntryCommand"]').click();
  await expect(page.locator('[data-table="SdcEntries"]')).toContainText(
    "قيد الإثبات",
  );
  await expect(
    page.locator('[data-display-binding="SdcBalanceText"]'),
  ).toHaveText("0,00 دج");
  await page
    .locator('[data-binding="SdcEvidenceReference"]')
    .fill("SYN-BROWSER-EVIDENCE");
  await page.locator('[data-command="PostSelectedSdcEntryCommand"]').click();
  await expect(
    page.locator('[data-display-binding="SdcBalanceText"]'),
  ).toHaveText("100,25 دج");
  await expect(
    page.locator('[data-command="PostSelectedSdcEntryCommand"]'),
  ).toBeDisabled();
  await page.reload();
  await expect(
    page.locator('[data-display-binding="SdcBalanceText"]'),
  ).toHaveText("100,25 دج");
  await expect(page.locator('[data-table="SdcEntries"]')).toContainText(
    "SYN-BROWSER-EVIDENCE",
  );
  await page.getByRole("button", { name: "تسجيل الخروج" }).click();
  await expect(
    page.getByRole("heading", { name: "قاعدة البيانات المحلية المشفّرة" }),
  ).toBeVisible();
  await expect(page.locator(".desktop-window")).toHaveCount(0);
});
