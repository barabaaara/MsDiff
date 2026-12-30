// 作業用コピーを読み、1ページずつ並べて表示する。この後、MsDiffの本体がPDFに印刷する。
import { showSlides } from "./slides.js";
import { showWord } from "./word.js";

/**
 * @param {string} url 作業用コピーの場所
 * @param {"word" | "slides"} kind
 * @returns 紙の大きさと、紙ごとの、実際に使う大きさ（CSSのピクセル）
 */
async function show(url, kind) {
  const container = document.getElementById("pages");
  container.replaceChildren();
  const response = await fetch(url);
  if (!response.ok) throw new Error(`fetch ${response.status}`);
  const data = await response.arrayBuffer();
  const pages = kind === "word" ? await showWord(data, container) : await showSlides(data, container);
  await document.fonts.ready;

  // 紙の大きさは1つしか指定できない。最も大きいページに合わせ、余った部分は、本体が表示するときに切り落とす
  const width = Math.ceil(Math.max(...pages.map(p => p.width)));
  const height = Math.ceil(Math.max(...pages.map(p => p.height)));
  for (const sheet of container.querySelectorAll(".sheet")) {
    // containを付けないと、紙の途中に置いた図形が、次の紙に送られることがある。strictにすると、段落番号がページごとに1に戻ってしまう
    Object.assign(sheet.style, { width: `${width}px`, height: `${height}px`, contain: "size layout paint" });
  }

  // 端数でページがあふれて、余分な紙が出ないように、紙を少しだけ大きくする
  const paper = { width: width + 2, height: height + 2 };
  document.getElementById("paper").textContent = `@page { size: ${paper.width}px ${paper.height}px; margin: 0; }`;
  return { ...paper, pages };
}

window.msdiff = {
  show,

  /** 本体から呼ぶ。終わったら結果を送る。 */
  async start(url, kind) {
    const send = message => window.chrome.webview.postMessage(message);
    try {
      send(await show(url, kind));
    } catch (error) {
      send({ error: error?.name ?? "Error" }); // 説明文には文書の中身が入ることがあるので、種類だけを送る
    }
  },
};
