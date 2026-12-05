import test from "node:test";
import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import { fileURLToPath } from "node:url";
import { createHash } from "node:crypto";
import { readFileSync } from "node:fs";
import React from "react";
import { renderToStaticMarkup } from "react-dom/server";
import { transformWithEsbuild } from "vite";

const contract = JSON.parse(
  readFileSync(
    new URL("../src/generated/desktop-contract.json", import.meta.url),
    "utf8",
  ),
);
const xaml = readFileSync(
  new URL("../../src/NotaryPro.Desktop/MainWindow.xaml", import.meta.url),
  "utf8",
);
const nodes = [];
function walk(node) {
  nodes.push(node);
  for (const child of node.children || []) walk(child);
}
walk(contract.tree);

test("contract tracks the exact Windows source and does not assert verified parity", () => {
  assert.equal(
    contract.sourceSha256,
    createHash("sha256").update(xaml.replace(/\r\n/g, "\n")).digest("hex"),
  );
  assert.equal(
    contract.verification,
    "UNVERIFIED_NOT_ACCEPTED_AS_WINDOWS_PARITY",
  );
  assert.equal(
    nodes.filter((n) => n.type === "DataGrid").length,
    (xaml.match(/<DataGrid\s/g) || []).length,
  );
  assert.equal(
    nodes.filter((n) => n.type === "DataGridTextColumn").length,
    (xaml.match(/<DataGridTextColumn\s/g) || []).length,
  );
  const sourceCommands = [
    ...new Set(
      [...xaml.matchAll(/Command="\{Binding (\w+)\}"/g)].map((m) => m[1]),
    ),
  ].sort();
  assert.deepEqual(contract.inventory.commands, sourceCommands);
  assert.equal(contract.inventory.commands.length, 48);
  assert.equal(contract.inventory.editableProperties.length, 124);
  assert.equal(contract.inventory.tables.length, 25);
});

test("renderer exposes every source input, command, table and column in original order (structural only)", async () => {
  // Compile the real JSX renderer for SSR; this fixture tests structure, not financial behavior or WPF pixels.
  let source = readFileSync(
    new URL("../src/DesktopRenderer.jsx", import.meta.url),
    "utf8",
  );
  source = source.replace(/\r\n/g, "\n");
  source = source.replace(/import "\.\/[^"\n]+\.css";\n/g, "");
  source = source.replace(
    'import contract from "./generated/desktop-contract.json";',
    `const contract = ${JSON.stringify(contract)};`,
  );
  source = source.replace(
    'from "react"',
    `from ${JSON.stringify(new URL("../node_modules/react/index.js", import.meta.url).href)}`,
  );
  const transformed = await transformWithEsbuild(
    source,
    "DesktopRenderer.jsx",
    { loader: "jsx", jsx: "transform" },
  );
  const { default: Renderer } = await import(
    `data:text/javascript;base64,${Buffer.from(transformed.code).toString("base64")}`
  );
  const html = renderToStaticMarkup(
    React.createElement(Renderer, {
      snapshot: {
        values: {},
        commands: {},
        nullableInputs: [],
        unverifiedPlatformActions: ["PrintPromoterPaymentReportCommand"],
      },
      drafts: {},
      busy: false,
      change() {},
      select() {},
      execute() {},
    }),
  );
  const bindings = new Set(
    [...html.matchAll(/data-(?:binding|selection-binding)="(\w+)"/g)].map(
      (m) => m[1],
    ),
  );
  assert.deepEqual([...bindings].sort(), contract.inventory.editableProperties);
  assert.deepEqual(
    [...html.matchAll(/data-command="(\w+)"/g)].map((m) => m[1]),
    nodes
      .filter((n) => n.bindings?.Command)
      .map((n) => n.bindings.Command.path),
  );
  assert.deepEqual(
    [...html.matchAll(/data-table="(\w+)"/g)].map((m) => m[1]),
    contract.inventory.tables.map((t) => t.source),
  );
  assert.equal((html.match(/<th /g) || []).length, 0); // Plain <th>, no substituted React table design.
  assert.equal((html.match(/<th>/g) || []).length, 182);
  assert.deepEqual(
    [...html.matchAll(/<th>(.*?)<\/th>/gs)].map((match) => match[0]),
    contract.inventory.tables.flatMap((table) =>
      table.columns.map((column) =>
        renderToStaticMarkup(React.createElement("th", null, column.label)),
      ),
    ),
  );
  assert.match(html, /data-native-handler="CreateBackup_Click" disabled/);
  assert.doesNotMatch(html, /<nav/);
});

// A passing structural test must never silently turn an incomplete port into an accepted review tool.
test("acceptance gate refuses the unverified implementation", () => {
  const result = spawnSync(
    process.execPath,
    [fileURLToPath(new URL("../check-parity.mjs", import.meta.url))],
    { encoding: "utf8" },
  );
  assert.equal(result.status, 1);
  assert.match(result.stderr, /NOT ACCEPTED/);
});
