// ページの区切りが保存されていない文書は、全体が1つの長いページになる。紙の高さに合わせて分ける。

/** 紙から少しはみ出しただけなら、分けずに見せる。フォントの違いで、行の高さが変わることがある。 */
const MAX_RATIO = 1.2;

/** @returns {HTMLElement[]} 分けた後のページ */
export function splitPage(section) {
  const paper = parseFloat(getComputedStyle(section).minHeight);
  const articles = [...section.children].filter(e => e.localName === "article");
  if (!(paper > 0) || section.offsetHeight <= paper * MAX_RATIO || articles.length === 0) return [section];
  const others = section.offsetHeight - articles.reduce((sum, a) => sum + a.offsetHeight, 0); // 余白、ヘッダー、フッター
  const room = paper - others;
  if (room < paper / 4) return [section];

  // ヘッダーとフッターはすべてのページに、脚注は最後のページに置く
  const copy = name => [...section.children].filter(e => e.localName === name).map(e => e.cloneNode(true));
  const notes = [...section.children].filter(e => !["header", "article", "footer"].includes(e.localName));
  const units = divide(articles.flatMap(getUnits), room);
  const pages = units.map((u, i) => {
    const page = section.cloneNode(false);
    page.append(...copy("header"), createArticle(u), ...(i === units.length - 1 ? notes : []), ...copy("footer"));
    return page;
  });
  section.replaceWith(...pages);
  return pages;
}

/** 分けられる最小の単位（段落と、表の行）を、位置とともに並べる。 */
function getUnits(article) {
  const units = [];
  for (const element of article.children) {
    const rows = element.localName === "table" ? [...element.rows] : [];
    if (rows.length === 0) {
      const { top, bottom } = element.getBoundingClientRect();
      units.push({ article, element, top, bottom, canStart: true });
      continue;
    }

    let mergedUntil = 0; // 縦に結合したセルの途中では、分けない
    rows.forEach((row, i) => {
      const { top, bottom } = row.getBoundingClientRect();
      units.push({ article, table: element, element: row, top, bottom, canStart: i >= mergedUntil });
      mergedUntil = Math.max(mergedUntil, ...[...row.cells].map(c => i + c.rowSpan));
    });
  }

  return units;
}

function divide(units, room) {
  const pages = [[]];
  let top = units[0]?.top ?? 0;
  for (const unit of units) {
    if (unit.canStart && pages.at(-1).length > 0 && unit.bottom - top > room) {
      pages.push([]);
      top = unit.top;
    }

    pages.at(-1).push(unit);
  }

  return pages;
}

function createArticle(units) {
  const article = (units[0]?.article ?? document.createElement("article")).cloneNode(false);
  let table = null, copy = null;
  for (const unit of units) {
    if (!unit.table) {
      article.append(unit.element);
      table = null;
      continue;
    }

    if (unit.table !== table) {
      table = unit.table;
      copy = table.cloneNode(false);
      for (const columns of table.querySelectorAll(":scope > colgroup")) copy.append(columns.cloneNode(true));
      article.append(copy);
    }

    copy.append(unit.element);
  }

  return article;
}
