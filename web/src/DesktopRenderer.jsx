import React from "react";
import contract from "./generated/desktop-contract.json";
import "./desktop.css";
import "./generated/desktop-contract.css";

export function member(value, path) {
  if (!value || !path) return undefined;
  return value[path] ?? value[path[0].toLowerCase() + path.slice(1)];
}

// Every rendered control is sourced from MainWindow.xaml. No parallel hand-designed screens.
export default function DesktopRenderer({
  snapshot,
  drafts,
  busy,
  change,
  select,
  execute,
  nativeActions = {},
}) {
  const values = { ...snapshot.values, ...drafts };
  function binding(node, property, source = values) {
    const expression = node.bindings?.[property];
    if (!expression) return node.props[property];
    const value = member(source, expression.path);
    return expression.format
      ? expression.format.replace("{0}", value ?? "")
      : value;
  }
  function render(node, label) {
    const { type, props, id, children = [] } = node;
    const className = `wpf-${type} xaml-${id}`;
    const common = { className, "data-xaml-id": id, title: props.ToolTip };
    const childrenViews = () =>
      children.map((child, index) => (
        <React.Fragment key={child.id}>
          {render(
            child,
            children[index - 1]?.type === "TextBlock"
              ? binding(children[index - 1], "Text")
              : undefined,
          )}
        </React.Fragment>
      ));
    if (type.includes(".") || type.endsWith("Definition")) return null;
    if (type === "TextBlock")
      return (
        <div
          {...common}
          data-display-binding={node.bindings?.Text?.path}
          role={
            node.bindings?.Text?.path === "StatusMessage" ? "status" : undefined
          }
        >
          {String(binding(node, "Text") ?? "")}
        </div>
      );
    if (type === "TextBox") {
      const name = node.bindings.Text.path;
      return (
        <input
          {...common}
          aria-label={label || name}
          data-binding={name}
          name={name}
          value={values[name] ?? ""}
          disabled={busy}
          onChange={(event) => change(name, event.target.value)}
          onBlur={(event) => {
            // A following command/selection submits the same draft; do not swallow its click with a competing request.
            const nextAction = event.relatedTarget?.closest?.(
              "[data-command], [data-table], select",
            );
            if (
              name === "FileSearchText" &&
              Object.hasOwn(drafts, name) &&
              !nextAction &&
              !busy
            )
              select(name, values[name] ?? "");
          }}
        />
      );
    }
    if (type === "DatePicker") {
      const name = node.bindings.SelectedDate.path;
      return (
        <input
          {...common}
          type="date"
          aria-label={label || name}
          data-binding={name}
          value={String(values[name] ?? "").slice(0, 10)}
          disabled={busy}
          onChange={(event) =>
            change(
              name,
              event.target.value ? `${event.target.value}T00:00:00` : null,
            )
          }
        />
      );
    }
    if (type === "ComboBox") {
      const name = node.bindings.SelectedValue.path;
      const options = binding(node, "ItemsSource") || [];
      return (
        <select
          {...common}
          aria-label={label || name}
          data-binding={name}
          disabled={busy}
          value={values[name] ?? ""}
          onChange={(event) => select(name, event.target.value || null)}
        >
          <option value="" disabled={!snapshot.nullableInputs.includes(name)}>
            —
          </option>
          {options.map((option, index) => (
            <option
              key={String(member(option, props.SelectedValuePath) ?? index)}
              value={member(option, props.SelectedValuePath) ?? ""}
            >
              {String(member(option, props.DisplayMemberPath) ?? "")}
            </option>
          ))}
        </select>
      );
    }
    if (type === "Button") {
      const command = node.bindings?.Command?.path;
      const nativeAction = nativeActions[props.Click];
      const enabled = command ? snapshot.commands[command] : !!nativeAction;
      return (
        <button
          {...common}
          type="button"
          data-command={command}
          data-native-handler={props.Click}
          disabled={busy || !enabled}
          title={
            nativeAction
              ? "نسخة مشفّرة عبر التنزيل؛ تحقق من حفظ الملف على جهازك. مطابقة المنصة غير معتمدة بعد."
              : !command || snapshot.unverifiedPlatformActions.includes(command)
                ? "وظيفة نظامية غير مطابقة بعد؛ لا يُدّعى تنفيذها في المتصفح."
                : props.ToolTip
          }
          onClick={() => (command ? execute(command) : nativeAction?.())}
        >
          {props.Content}
        </button>
      );
    }
    if (type === "DataGrid") {
      const rows = binding(node, "ItemsSource") || [];
      const columns =
        children.find((child) => child.type === "DataGrid.Columns")?.children ||
        [];
      const selection = node.bindings?.SelectedValue?.path;
      const source = node.bindings.ItemsSource.path;
      return (
        <div {...common} data-table={source} data-selection-binding={selection}>
          <table aria-label={source}>
            <colgroup>
              {columns.map((column) => (
                <col key={column.id} className={`xaml-${column.id}`} />
              ))}
            </colgroup>
            <thead>
              <tr>
                {columns.map((column) => (
                  <th key={column.id}>{column.props.Header}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {rows.map((row, index) => {
                const selected =
                  selection &&
                  String(member(row, props.SelectedValuePath)) ===
                    String(values[selection]);
                return (
                  <tr
                    key={String(member(row, props.SelectedValuePath) ?? index)}
                    aria-selected={selection ? !!selected : undefined}
                    className={selected ? "wpf-selected" : ""}
                    tabIndex={selection && !busy ? 0 : undefined}
                    onClick={() => {
                      if (selection && !busy)
                        select(selection, member(row, props.SelectedValuePath));
                    }}
                    onKeyDown={(event) => {
                      if (
                        selection &&
                        !busy &&
                        ["Enter", " "].includes(event.key)
                      ) {
                        event.preventDefault();
                        select(selection, member(row, props.SelectedValuePath));
                      }
                    }}
                  >
                    {columns.map((column) => (
                      <td
                        key={column.id}
                        title={String(binding(column, "Binding", row) ?? "")}
                      >
                        {String(binding(column, "Binding", row) ?? "")}
                      </td>
                    ))}
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      );
    }
    return <div {...common}>{childrenViews()}</div>;
  }
  return <div className="desktop-window">{render(contract.tree)}</div>;
}
