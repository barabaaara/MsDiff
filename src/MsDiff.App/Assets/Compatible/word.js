// Word：docx-previewで描き、足りない部分（図形とページ分け）を補う。
import { fixTextBoxes, simplifyShapes } from "./word-shapes.js";
import { splitPage } from "./word-pages.js";

export async function showWord(data, container) {
  await window.docx.renderAsync(await simplifyShapes(data), container, container, {
    inWrapper: false,
    ignoreLastRenderedPageBreak: false, // Wordが保存した、ページの区切りを使う
    renderAltChunks: false,
  });
  await new Promise(resolve => requestAnimationFrame(resolve)); // docx-previewは、図形の大きさを後から決める
  fixTextBoxes(container);

  const pages = [];
  for (const section of [...container.querySelectorAll("section.docx")].flatMap(splitPage)) {
    pages.push({ width: section.offsetWidth, height: section.offsetHeight });
    const sheet = document.createElement("div");
    sheet.className = "sheet";
    section.replaceWith(sheet);
    sheet.append(section);
  }

  return pages;
}
