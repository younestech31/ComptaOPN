import { defineConfig } from "@playwright/test";
import { fileURLToPath } from "node:url";
import { randomUUID } from "node:crypto";
import { resolve } from "node:path";
const root = fileURLToPath(new URL("../", import.meta.url));
export default defineConfig({
  testDir: "./e2e",
  timeout: 300000,
  expect: { timeout: 60000 },
  workers: 1,
  fullyParallel: false,
  use: { baseURL: "http://127.0.0.1:5081", browserName: "chromium" },
  webServer: {
    cwd: root,
    command:
      "dotnet run --project src/NotaryPro.Web/NotaryPro.Web.csproj --configuration Release --no-build --no-launch-profile -- --urls http://127.0.0.1:5081",
    url: "http://127.0.0.1:5081/api/health",
    reuseExistingServer: false,
    timeout: 60000,
    env: {
      ASPNETCORE_ENVIRONMENT: "Development",
      ComptaOPN__DatabasePath: resolve(
        root,
        "local-data/web-e2e",
        randomUUID(),
        "office.db",
      ),
      ComptaOPN__SetupToken:
        "synthetic-only-bootstrap-token-for-tests-00000001",
    },
  },
});
