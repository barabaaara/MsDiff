// docx-previewは、図形を古い書き方（VML）で読み、四角形と楕円しか描かない。ほかの形の図形も、四角形に直して、中の文字を見せる。

const VML = "urn:schemas-microsoft-com:vml";
const PARTS = /^word\/(document|header\d*|footer\d*|footnotes|endnotes)\.xml$/;

/** 図形を含むときだけ、図形を書き換えたファイルを作る。 */
export async function simplifyShapes(data) {
  const zip = await window.JSZip.loadAsync(data);
  let isChanged = false;
  for (const name of Object.keys(zip.files).filter(n => PARTS.test(n))) {
    const text = await zip.file(name).async("string");
    if (!text.includes(VML)) continue;
    const xml = new DOMParser().parseFromString(text, "application/xml");
    if (xml.querySelector("parsererror")) continue;
    for (const group of findAll(xml, "group").reverse()) flattenGroup(group);
    for (const shape of ["roundrect", "shape", "rect", "oval"].flatMap(n => findAll(xml, n))) simplify(shape);
    zip.file(name, new XMLSerializer().serializeToString(xml));
    isChanged = true;
  }

  return isChanged ? await zip.generateAsync({ type: "arraybuffer", compression: "STORE" }) : data;
}

const findAll = (xml, name) => [...xml.getElementsByTagNameNS(VML, name)];

function simplify(shape) {
  const hasText = shape.getElementsByTagNameNS("*", "txbxContent").length > 0;
  if (shape.localName === "shape" && !hasText) return; // 画像、または線など。四角形にすると、かえって分かりにくい
  const result = shape.ownerDocument.createElementNS(VML, shape.localName === "oval" ? "v:oval" : "v:rect");
  const isOn = (name, value) => shape.getAttribute(name) !== value && !["f", "false"].includes(shape.getAttribute(name));
  const color = name => shape.getAttribute(name)?.split(" ")[0]; // 「#5b9bd5 [3204]」のように、テーマの番号が付くことがある
  const style = readStyle(shape);
  result.setAttribute("style", writeStyle(place(style)));
  result.setAttribute("fillcolor", isOn("filled") ? color("fillcolor") ?? "white" : "none");
  for (const child of [...shape.children]) if (!["stroke", "fill"].includes(child.localName)) result.append(child);
  if (isOn("stroked")) {
    const stroke = shape.ownerDocument.createElementNS(VML, "v:stroke");
    stroke.setAttribute("color", color("strokecolor") ?? "black");
    stroke.setAttribute("weight", shape.getAttribute("strokeweight") ?? "0.75pt");
    result.append(stroke);
  }

  for (const box of result.getElementsByTagNameNS(VML, "textbox")) box.setAttribute("fillcolor", style["v-text-anchor"] ?? "top"); // 決まった属性しか引き継がれないので、文字の位置を色の属性に入れておく
  shape.replaceWith(result);
}

/** グループの中の図形は、位置がグループの中の目盛りで書かれている。長さに直して、グループの外に出す。 */
function flattenGroup(group) {
  const parent = group.parentElement;
  const [style, inner] = [readStyle(group), parent.localName === "group" && parent.namespaceURI === VML];
  const [originX, originY] = readPair(group, "coordorigin", 0);
  const [sizeX, sizeY] = readPair(group, "coordsize", 1000);
  const unit = inner ? "" : "pt";
  const [width, height] = [readLength(style.width), readLength(style.height)];
  const [left, top] = inner ? [readLength(style.left), readLength(style.top)] : [readLength(style["margin-left"]), readLength(style["margin-top"])];
  const [scaleX, scaleY] = [width / sizeX || 1, height / sizeY || 1];
  for (const child of [...group.children]) {
    if (!["rect", "roundrect", "oval", "shape", "group", "line"].includes(child.localName)) continue;
    const own = readStyle(child);
    const [x, y] = [left + (readLength(own.left) - originX) * scaleX, top + (readLength(own.top) - originY) * scaleY];
    if (inner) Object.assign(own, { left: `${x}`, top: `${y}` });
    else {
      delete own.left;
      delete own.top;
      Object.assign(own, { position: "absolute", "margin-left": `${x}pt`, "margin-top": `${y}pt` });
      for (const name of ["mso-position-horizontal-relative", "mso-position-vertical-relative", "z-index"]) if (style[name]) own[name] = style[name];
    }

    Object.assign(own, { width: `${readLength(own.width) * scaleX}${unit}`, height: `${readLength(own.height) * scaleY}${unit}` });
    child.setAttribute("style", writeStyle(own));
    parent.insertBefore(child, group);
  }

  group.remove();
}

/** 図形の位置の基準を、CSSの書き方に直す。基準が文字のときは、書かれた場所からの距離になる。 */
function place(style) {
  const result = {};
  for (const name of ["position", "margin-left", "margin-top", "width", "height", "z-index"]) if (style[name]) result[name] = style[name];
  if (style["mso-position-horizontal-relative"] === "page") result.left = "0";
  if (style["mso-position-vertical-relative"] === "page") result.top = "0";
  return result;
}

/** 四角形の要素の中に置かれた文字は、そのままでは表示されない。四角形の隣に移す。 */
export function fixTextBoxes(container) {
  for (const box of container.querySelectorAll("svg :not(svg) > foreignObject")) {
    const shape = box.closest("svg > *");
    const anchor = box.getAttribute("fill") ?? "";
    box.removeAttribute("fill");
    const body = document.createElement("div");
    body.className = "textbox";
    body.style.justifyContent = anchor.startsWith("middle") ? "center" : anchor.startsWith("bottom") ? "flex-end" : "flex-start";
    body.append(...box.childNodes);
    box.append(body);
    shape.after(box);
  }
}

const readStyle = element => Object.fromEntries((element.getAttribute("style") ?? "").split(";")
  .map(s => s.split(":").map(t => t.trim())).filter(p => p.length === 2 && p[0] !== ""));

const writeStyle = style => Object.entries(style).map(([name, value]) => `${name}:${value}`).join(";");

const readPair = (element, name, initial) => {
  const [x, y] = (element.getAttribute(name) ?? "").split(",").map(v => parseFloat(v));
  return [Number.isFinite(x) ? x : initial, Number.isFinite(y) ? y : initial];
};

/** 長さをポイントで返す。単位のないものは、数字のまま返す。 */
const readLength = text => {
  const value = parseFloat(text ?? "");
  if (!Number.isFinite(value)) return 0;
  const units = { in: 72, cm: 72 / 2.54, mm: 72 / 25.4, px: 0.75 };
  return value * (units[/[a-z]+$/.exec(text.trim())?.[0]] ?? 1);
};
