import DOMPurify from 'dompurify';

/**
 * Second sanitization of server-rendered Doc HTML (the server already escapes raw HTML and
 * removes unsafe URLs). Only ordinary HTML elements and attributes survive.
 */
export function sanitizeDocHtml(html: string): string {
  return DOMPurify.sanitize(html, {
    USE_PROFILES: { html: true },
    FORBID_TAGS: ['style', 'form', 'input', 'button', 'iframe', 'object', 'embed'],
    FORBID_ATTR: ['style'],
  });
}

/** Top-level nodes of sanitized HTML as Doc blocks; loose text is wrapped in a paragraph. */
export function htmlBlocks(html: string, doc: Document = document): HTMLElement[] {
  const template = doc.createElement('template');
  template.innerHTML = sanitizeDocHtml(html);
  const blocks: HTMLElement[] = [];
  for (const node of [...template.content.childNodes]) {
    if (node.nodeType === Node.ELEMENT_NODE) {
      const el = node as HTMLElement;
      el.classList.add('doc-md');
      blocks.push(el);
    } else if (node.nodeType === Node.TEXT_NODE && node.textContent?.trim()) {
      const p = doc.createElement('p');
      p.className = 'doc-md';
      p.textContent = node.textContent;
      blocks.push(p);
    }
  }
  return blocks;
}
