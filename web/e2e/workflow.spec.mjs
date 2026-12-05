import { test, expect } from "@playwright/test";
import { readFile } from "node:fs/promises";
import { createHash } from "node:crypto";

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
  const backupButton = page.locator(
    '[data-native-handler="CreateBackup_Click"]',
  );
  await expect(backupButton).toBeEnabled();
  let backupRequests = 0;
  page.on("request", (request) => {
    if (new URL(request.url()).pathname === "/api/backups/download")
      backupRequests++;
  });
  await backupButton.click();
  const backupDialog = page.getByRole("dialog", {
    name: "تأكيد النسخ الاحتياطي المشفّر",
  });
  await expect(backupDialog).toBeVisible();
  await backupDialog
    .getByRole("button", { name: "إلغاء", exact: true })
    .click();
  await expect(backupDialog).toHaveCount(0);
  expect(backupRequests).toBe(0);
  await backupButton.click();
  await expect(backupDialog).toBeVisible();
  await page.keyboard.press("Escape");
  await expect(backupDialog).toHaveCount(0);
  expect(backupRequests).toBe(0);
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
  await backupButton.click();
  await backupDialog
    .getByRole("button", { name: "إنشاء النسخة وتجهيز التنزيل" })
    .click();
  const downloadLink = backupDialog.getByRole("link", {
    name: "تنزيل النسخة المتحقق منها",
  });
  await expect(downloadLink).toBeVisible();
  await expect(backupDialog.getByRole("status")).toContainText(
    "لم يُتحقق من حفظه على القرص",
  );
  const hashText = await backupDialog.locator("code").textContent();
  const downloadPromise = page.waitForEvent("download");
  await downloadLink.click();
  const download = await downloadPromise;
  expect(await download.failure()).toBeNull();
  expect(download.suggestedFilename()).toMatch(
    /^ComptaOPN-backup-\d{8}-\d{6}-[a-f0-9]{32}\.db$/,
  );
  const savedBytes = await readFile(await download.path());
  expect(
    createHash("sha256").update(savedBytes).digest("hex").toUpperCase(),
  ).toBe(hashText);
  expect(savedBytes.subarray(0, 16).toString()).not.toBe("SQLite format 3\0");
  expect(backupRequests).toBe(1);
  await backupDialog
    .getByRole("button", { name: "إغلاق", exact: true })
    .click();
  await expect(
    page.locator('[data-display-binding="SdcBalanceText"]'),
  ).toHaveText("100,25 دج");
  await page.getByRole("button", { name: "تسجيل الخروج" }).click();
  await expect(
    page.getByRole("heading", { name: "قاعدة البيانات المحلية المشفّرة" }),
  ).toBeVisible();
  await expect(page.locator(".desktop-window")).toHaveCount(0);
});
