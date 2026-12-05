import { readFileSync } from "node:fs";
const status = JSON.parse(
  readFileSync(new URL("./parity-status.json", import.meta.url), "utf8"),
);
const pending = Object.entries(status.gates)
  .filter(([, passed]) => passed !== true)
  .map(([name]) => name);
if (!status.accepted || pending.length) {
  console.error("NOT ACCEPTED as a Windows-equivalent review environment.");
  console.error(pending.map((name) => `- ${name}`).join("\n"));
  process.exitCode = 1;
} else {
  console.log(
    "Acceptance gates marked complete. Review the accompanying Windows/web test evidence before relying on this status.",
  );
}
