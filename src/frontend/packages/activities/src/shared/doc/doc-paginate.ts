/**
 * Splits Doc blocks into fixed A4 page bodies. Measurement is injected so the rules can be
 * tested without layout: `fits(body)` says whether the body's content fits its box, and
 * `lines(el)` says how many text lines a block takes.
 *
 * Rules: headings stay with the next block; tables split by row and repeat the header row;
 * code splits by line; lists split by item and keep their numbering; other text splits by word
 * with at least two lines on each side. A block larger than an empty page is placed alone and
 * clipped.
 */

export interface DocMeasure {
  fits: (body: HTMLElement) => boolean;
  lines: (el: HTMLElement) => number;
}

export interface DocPageSlot {
  page: HTMLElement;
  body: HTMLElement;
}

const MIN_LINES = 2;
const MAX_TOKEN = 40;

const isKeepWithNext = (el: Element | null): boolean =>
  !!el && (/^H[1-6]$/.test(el.tagName) || el.hasAttribute('data-keep-with-next'));

export function paginate(
  blocks: readonly HTMLElement[],
  createPage: () => DocPageSlot,
  measure: DocMeasure
): DocPageSlot[] {
  const pages = [createPage()];
  const queue = [...blocks];
  let current = pages[0]!;
  while (queue.length > 0) {
    const block = queue.shift()!;
    current.body.appendChild(block);
    if (measure.fits(current.body)) continue;
    block.remove();

    const split = splitToFit(block, current.body, measure);
    if (split) {
      current.body.appendChild(split[0]);
      queue.unshift(split[1]);
    } else if (current.body.childElementCount === 0) {
      block.classList.add('doc-clipped');
      current.body.appendChild(block);
      continue;
    }

    // A heading must not end a page: carry trailing headings over with the block that follows.
    const carried: Element[] = [];
    if (!split) {
      while (
        isKeepWithNext(current.body.lastElementChild) &&
        current.body.childElementCount > carried.length + 1
      ) {
        carried.unshift(current.body.lastElementChild!);
        current.body.lastElementChild!.remove();
      }
      queue.unshift(block);
    }
    current = createPage();
    pages.push(current);
    for (const el of carried) current.body.appendChild(el);
  }
  return pages;
}

/** Split `block` so that the first part, appended to `body`, fits. The body is left unchanged. */
export function splitToFit(
  block: HTMLElement,
  body: HTMLElement,
  measure: DocMeasure
): [HTMLElement, HTMLElement] | null {
  const tag = block.tagName;
  if (tag === 'TABLE') return splitTable(block, body, measure);
  if (tag === 'PRE') return splitPre(block, body, measure);
  if (tag === 'UL' || tag === 'OL') return splitList(block, body, measure);
  if (/^H[1-6]$/.test(tag)) return null;
  const children = [...block.children] as HTMLElement[];
  if (children.length > 1 && block.childNodes.length === children.length) {
    return splitChildren(block, children, body, measure);
  }
  return splitText(block, body, measure);
}

/** Largest count in [1, max] for which `attempt(count)` fits, or 0. Counts are monotonic. */
function largestFitting(max: number, attempt: (count: number) => boolean): number {
  let low = 0;
  let high = max;
  while (low < high) {
    const mid = Math.ceil((low + high) / 2);
    if (attempt(mid)) low = mid;
    else high = mid - 1;
  }
  return low;
}

function tryHead(body: HTMLElement, head: HTMLElement, measure: DocMeasure): boolean {
  body.appendChild(head);
  const ok = measure.fits(body);
  head.remove();
  return ok;
}

function splitTable(table: HTMLElement, body: HTMLElement, measure: DocMeasure) {
  const thead = table.querySelector(':scope > thead');
  const rows = [...table.querySelectorAll(':scope > tbody > tr, :scope > tr')];
  const build = (part: Element[]) => {
    const copy = table.cloneNode(false) as HTMLElement;
    if (thead) copy.appendChild(thead.cloneNode(true));
    const tbody = table.ownerDocument.createElement('tbody');
    for (const row of part) tbody.appendChild(row.cloneNode(true));
    copy.appendChild(tbody);
    return copy;
  };
  const count = largestFitting(rows.length - 1, (n) =>
    tryHead(body, build(rows.slice(0, n)), measure)
  );
  if (count === 0) return null;
  const tail = build(rows.slice(count));
  tail.setAttribute('data-doc-continued', '');
  return [build(rows.slice(0, count)), tail] as [HTMLElement, HTMLElement];
}

function splitPre(pre: HTMLElement, body: HTMLElement, measure: DocMeasure) {
  const code = pre.querySelector(':scope > code');
  const lines = (pre.textContent ?? '').split('\n');
  const build = (part: string[]) => {
    const copy = pre.cloneNode(false) as HTMLElement;
    if (code) {
      const inner = code.cloneNode(false) as HTMLElement;
      inner.textContent = part.join('\n');
      copy.appendChild(inner);
    } else {
      copy.textContent = part.join('\n');
    }
    return copy;
  };
  const count = largestFitting(
    lines.length - MIN_LINES,
    (n) => n >= MIN_LINES && tryHead(body, build(lines.slice(0, n)), measure)
  );
  if (count < MIN_LINES) return null;
  const tail = build(lines.slice(count));
  tail.setAttribute('data-doc-continued', '');
  return [build(lines.slice(0, count)), tail] as [HTMLElement, HTMLElement];
}

function splitList(list: HTMLElement, body: HTMLElement, measure: DocMeasure) {
  const items = [...list.children].filter((el) => el.tagName === 'LI');
  const build = (part: Element[], start?: number) => {
    const copy = list.cloneNode(false) as HTMLElement;
    if (start !== undefined) copy.setAttribute('start', String(start));
    for (const item of part) copy.appendChild(item.cloneNode(true));
    return copy;
  };
  const count = largestFitting(items.length - 1, (n) =>
    tryHead(body, build(items.slice(0, n)), measure)
  );
  if (count === 0) return null;
  const first = Number(list.getAttribute('start') ?? '1') || 1;
  const tail = build(items.slice(count), list.tagName === 'OL' ? first + count : undefined);
  tail.setAttribute('data-doc-continued', '');
  return [build(items.slice(0, count)), tail] as [HTMLElement, HTMLElement];
}

function splitChildren(
  container: HTMLElement,
  children: HTMLElement[],
  body: HTMLElement,
  measure: DocMeasure
) {
  const build = (part: HTMLElement[]) => {
    const copy = container.cloneNode(false) as HTMLElement;
    for (const child of part) copy.appendChild(child.cloneNode(true));
    return copy;
  };
  const count = largestFitting(children.length - 1, (n) =>
    tryHead(body, build(children.slice(0, n)), measure)
  );
  if (count === 0) return null;
  const tail = build(children.slice(count));
  tail.setAttribute('data-doc-continued', '');
  return [build(children.slice(0, count)), tail] as [HTMLElement, HTMLElement];
}

interface TokenStart {
  node: Text;
  offset: number;
}

/** Word starts in document order; tokens never span text nodes and long runs are cut every 40 characters. */
function tokenStarts(root: HTMLElement): TokenStart[] {
  const starts: TokenStart[] = [];
  const walker = root.ownerDocument.createTreeWalker(root, NodeFilter.SHOW_TEXT);
  for (let node = walker.nextNode() as Text | null; node; node = walker.nextNode() as Text | null) {
    const text = node.data;
    const pattern = /\S+\s*/g;
    for (let match = pattern.exec(text); match; match = pattern.exec(text)) {
      const word = match[0].trimEnd();
      for (let i = 0; i < word.length; i += MAX_TOKEN)
        starts.push({ node, offset: match.index + i });
    }
  }
  return starts;
}

/** A copy of `el` holding only the text before (head) or from (tail) token `count`. */
function truncate(el: HTMLElement, count: number, keep: 'head' | 'tail'): HTMLElement {
  const copy = el.cloneNode(true) as HTMLElement;
  const starts = tokenStarts(copy);
  const cut = starts[count];
  if (!cut) return copy;
  const range = copy.ownerDocument.createRange();
  if (keep === 'head') {
    range.setStart(cut.node, cut.offset);
    range.setEnd(copy, copy.childNodes.length);
  } else {
    range.setStart(copy, 0);
    range.setEnd(cut.node, cut.offset);
  }
  range.deleteContents();
  if (keep === 'head') trimTrailingSpace(copy);
  return copy;
}

function trimTrailingSpace(el: HTMLElement): void {
  const walker = el.ownerDocument.createTreeWalker(el, NodeFilter.SHOW_TEXT);
  let last: Text | null = null;
  for (let node = walker.nextNode() as Text | null; node; node = walker.nextNode() as Text | null)
    last = node;
  if (last) last.data = last.data.trimEnd();
}

function splitText(block: HTMLElement, body: HTMLElement, measure: DocMeasure) {
  const total = tokenStarts(block).length;
  if (total < 2) return null;
  const headFits = (n: number) => tryHead(body, truncate(block, n, 'head'), measure);
  let count = largestFitting(total - 1, headFits);
  // Leave at least two lines on each side (no orphan or widow line).
  while (count > 0 && measure.lines(truncate(block, count, 'tail')) < MIN_LINES) count--;
  if (count === 0 || measure.lines(truncate(block, count, 'head')) < MIN_LINES) return null;
  const tail = truncate(block, count, 'tail');
  tail.setAttribute('data-doc-continued', '');
  return [truncate(block, count, 'head'), tail] as [HTMLElement, HTMLElement];
}
