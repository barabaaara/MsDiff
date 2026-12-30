// PowerPoint：pptx-rendererで、スライドを1枚ずつ描く。
import { PptxViewer, RECOMMENDED_ZIP_LIMITS, buildPresentation, parseZip } from "./lib/pptx-renderer.browser.es.js";

export async function showSlides(data, container) {
  const viewer = new PptxViewer(document.createElement("div"), { fitMode: "none", pdfjs: false });
  viewer.load(buildPresentation(await parseZip(data, RECOMMENDED_ZIP_LIMITS)));
  const handles = [];
  for (let i = 0; i < viewer.slideCount; i++) {
    const sheet = document.createElement("div");
    sheet.className = "sheet";
    container.append(sheet);
    handles.push(viewer.renderSlideToContainer(i, sheet, 1));
  }

  await Promise.all(handles.map(h => h?.ready));

  // 影やぼかしがあると、印刷に何十倍もの時間がかかる
  for (const element of container.querySelectorAll("[filter]")) element.removeAttribute("filter");
  return handles.map(() => ({ width: viewer.slideWidth, height: viewer.slideHeight }));
}
