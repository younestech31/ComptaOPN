#!/usr/bin/env python3
"""Extract the actual WPF control tree. This is a source inventory, NOT proof of parity."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parent.parent
SOURCE = ROOT / "src/NotaryPro.Desktop/MainWindow.xaml"
APP = ROOT / "src/NotaryPro.Desktop/App.xaml"
PASSWORD = ROOT / "src/NotaryPro.Desktop/DatabasePasswordWindow.xaml"
OUTPUT = ROOT / "web/src/generated/desktop-contract.json"
CSS_OUTPUT = OUTPUT.with_suffix(".css")
SUPPORTED = {
    "Window", "Grid", "Grid.RowDefinitions", "Grid.ColumnDefinitions", "RowDefinition",
    "ColumnDefinition", "ScrollViewer", "StackPanel", "Border", "DockPanel", "UniformGrid",
    "TextBlock", "Button", "TextBox", "ComboBox", "DatePicker", "DataGrid", "DataGrid.Columns",
    "DataGridTextColumn",
}
BINDING = re.compile(r"^\{Binding ([A-Za-z][A-Za-z0-9]*)(?:, (.*))?\}$")


def local(name):
    return name.rsplit("}", 1)[-1]


def build():
    inputs, commands, handlers, tables = set(), set(), set(), []
    count = 0
    def convert(element):
        nonlocal count
        tag = local(element.tag)
        if tag not in SUPPORTED:
            raise ValueError(f"Unsupported WPF control: {tag}; implement it before regenerating")
        count += 1
        attrs = {local(k): v for k, v in element.attrib.items()}
        node = {"id": count, "type": tag, "props": attrs}
        bindings = {}
        for key, value in attrs.items():
            match = BINDING.fullmatch(value)
            if match:
                bindings[key] = {"path": match[1]}
                options = match[2] or ""
                if "StringFormat=" in options:
                    bindings[key]["format"] = options.split("StringFormat=", 1)[1].removeprefix("{}")
            elif value.startswith("{Binding"):
                raise ValueError(f"Unsupported binding expression: {value}")
        if bindings:
            node["bindings"] = bindings
        for key in {"TextBox": ["Text"], "ComboBox": ["SelectedValue"], "DatePicker": ["SelectedDate"], "DataGrid": ["SelectedValue"]}.get(tag, []):
            if key in bindings:
                inputs.add(bindings[key]["path"])
        if "Command" in bindings:
            commands.add(bindings["Command"]["path"])
        if "Click" in attrs:
            handlers.add(attrs["Click"])
        if tag == "DataGrid":
            tables.append({"source": bindings["ItemsSource"]["path"], "columns": [
                {"label": col.attrib["Header"], "binding": BINDING.fullmatch(col.attrib["Binding"])[1]}
                for group in element if local(group.tag) == "DataGrid.Columns" for col in group
            ]})
        children = [convert(child) for child in element]
        if children:
            node["children"] = children
        return node

    tree = convert(ET.parse(SOURCE).getroot())
    resources, styles = {}, {}
    for element in ET.parse(APP).getroot().iter():
        tag = local(element.tag)
        if tag == "SolidColorBrush":
            resources[element.attrib["{http://schemas.microsoft.com/winfx/2006/xaml}Key"]] = element.attrib["Color"]
        elif tag == "Style":
            styles[element.attrib["TargetType"]] = {setter.attrib["Property"]: setter.attrib["Value"] for setter in element if local(setter.tag) == "Setter"}
    return {
        "schemaVersion": 1,
        "source": SOURCE.relative_to(ROOT).as_posix(),
        "sourceSha256": hashlib.sha256(SOURCE.read_text(encoding="utf-8").encode()).hexdigest(),
        "appSha256": hashlib.sha256(APP.read_text(encoding="utf-8").encode()).hexdigest(),
        "passwordWindowSha256": hashlib.sha256(PASSWORD.read_text(encoding="utf-8").encode()).hexdigest(),
        "passwordNativeHandlers": sorted({element.attrib["Click"] for element in ET.parse(PASSWORD).getroot().iter() if "Click" in element.attrib}),
        "viewModelSha256": hashlib.sha256((ROOT / "src/NotaryPro.Desktop/ViewModels/MainWindowViewModel.cs").read_text(encoding="utf-8").encode()).hexdigest(),
        "verification": "UNVERIFIED_NOT_ACCEPTED_AS_WINDOWS_PARITY",
        "resources": resources, "styles": styles, "tree": tree,
        "inventory": {"editableProperties": sorted(inputs), "commands": sorted(commands), "nativeHandlers": sorted(handlers), "tables": tables},
    }



def stylesheet(contract):
    def size(value):
        return value + "px" if re.fullmatch(r"[0-9.]+", value) else value

    def thickness(value):
        parts = value.split(",")
        if len(parts) == 1:
            return size(parts[0])
        if len(parts) == 2:
            return f"{size(parts[1])} {size(parts[0])}"
        left, top, right, bottom = parts
        return " ".join(map(size, [top, right, bottom, left]))

    def color(value):
        match = re.fullmatch(r"\{StaticResource (\w+)\}", value)
        if match:
            value = contract["resources"][match[1]]
        if re.fullmatch(r"#[0-9A-Fa-f]{8}", value):
            return "#" + value[3:] + value[1:3]
        return value

    def styles(props, tag):
        result = {}
        for name, value in props.items():
            if name in ("Margin", "Padding", "BorderThickness"):
                result[{"Margin":"margin", "Padding":"padding", "BorderThickness":"border-width"}[name]] = thickness(value)
            elif name in ("Background", "Foreground", "BorderBrush"):
                result[{"Background":"background", "Foreground":"color", "BorderBrush":"border-color"}[name]] = color(value)
            elif name in ("Width", "Height", "MinWidth", "MinHeight", "MaxHeight", "FontSize"):
                if tag == "Window" and name in ("Width", "Height"):
                    continue  # A browser viewport replaces the resizable native window frame.
                if re.fullmatch(r"[0-9.]+", value):
                    key = re.sub(r"(?<!^)([A-Z])", r"-\1", name).lower()
                    result[key] = size(value)
            elif name == "FontWeight":
                result["font-weight"] = {"Bold":"700", "SemiBold":"600", "Normal":"400"}[value]
            elif name == "FontFamily":
                result["font-family"] = f'"{value}", Arial, sans-serif'
            elif name == "CornerRadius":
                result["border-radius"] = size(value)
            elif name in ("Grid.Column", "Grid.Row"):
                result["grid-column" if name.endswith("Column") else "grid-row"] = str(int(value) + 1)
            elif name == "Orientation" and value == "Horizontal":
                result["flex-direction"] = "row"
            elif name == "HorizontalAlignment":
                result["align-self"] = {"Left":"flex-end", "Right":"flex-start", "Center":"center", "Stretch":"stretch"}[value]
                result["justify-self"] = {"Left":"end", "Right":"start", "Center":"center", "Stretch":"stretch"}[value]
            elif name == "VerticalAlignment":
                result["align-self"] = value.lower()
            elif name == "TextWrapping" and value == "Wrap":
                result["white-space"] = "pre-wrap"
            elif name == "TextTrimming":
                result.update({"overflow":"hidden", "text-overflow":"ellipsis"})
            elif name == "DockPanel.Dock":
                result["order"] = "1" if value == "Left" else "0"
        return ";".join(f"{key}:{value}" for key, value in result.items())

    lines = ["/* Generated from WPF XAML; do not edit. This is not visual verification. */"]
    for tag, props in contract["styles"].items():
        lines.append(f".desktop-window .wpf-{tag}{{{styles(props, tag)}}}")
        if tag == "DataGrid":
            if "AlternatingRowBackground" in props:
                lines.append(f".desktop-window .wpf-DataGrid tr:nth-child(even){{background:{color(props['AlternatingRowBackground'])}}}")
            for key, selector in [("ColumnHeaderHeight", "th"), ("RowHeight", "td")]:
                if key in props:
                    lines.append(f".desktop-window .wpf-DataGrid {selector}{{height:{size(props[key])}}}")
    def walk(node):
        props, tag = node["props"], node["type"]
        extra = ""
        for group in node.get("children", []):
            if group["type"] in ("Grid.ColumnDefinitions", "Grid.RowDefinitions"):
                axis = "columns" if "Column" in group["type"] else "rows"
                key = "Width" if axis == "columns" else "Height"
                def track(child):
                    value = child["props"].get(key, "*")
                    if value == "Auto": return "auto"
                    if value.endswith("*"): return f"minmax(0,{value[:-1] or '1'}fr)"
                    return size(value)
                extra += f";grid-template-{axis}:" + " ".join(track(child) for child in group.get("children", []))
        if tag == "UniformGrid":
            extra += f";grid-template-columns:repeat({int(props['Columns'])},minmax(0,1fr))"
        lines.append(f".desktop-window .xaml-{node['id']}{{{styles(props, tag)}{extra}}}")
        for child in node.get("children", []): walk(child)
    walk(contract["tree"])
    return "\n".join(lines) + "\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--check", action="store_true")
    args = parser.parse_args()
    # Compact generated asset: authoritative readable source remains the XAML.
    contract = build()
    content = json.dumps(contract, ensure_ascii=False, separators=(",", ":")) + "\n"
    css = stylesheet(contract)
    if args.check:
        if not OUTPUT.exists() or OUTPUT.read_text(encoding="utf-8") != content or not CSS_OUTPUT.exists() or CSS_OUTPUT.read_text(encoding="utf-8") != css:
            raise SystemExit("WPF contract is stale. Run python3 scripts/generate-desktop-contract.py")
        print("WPF source contract is current (not a runtime or visual parity assertion).")
    else:
        OUTPUT.parent.mkdir(parents=True, exist_ok=True)
        OUTPUT.write_text(content, encoding="utf-8")
        CSS_OUTPUT.write_text(css, encoding="utf-8")
        print(f"Generated {OUTPUT.relative_to(ROOT)}")

if __name__ == "__main__":
    main()
