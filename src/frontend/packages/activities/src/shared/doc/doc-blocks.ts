/**
 * Builds Doc blocks in reading order: a cover, sections listed in the contents, and fields made of
 * text, sanitized Markdown HTML, tables, lists or code. Every Doc kind uses the same pieces so the
 * pages look alike.
 */
import { htmlBlocks } from './doc-html';
import type { DocContent, DocTocItem } from './doc-types';

/** A fixed, locale-independent timestamp so the same document prints the same text everywhere. */
export function docTime(value: string | null | undefined): string {
  if (!value) return '—';
  const date = new Date(value);
  if (Number.isNaN(date.getTime())) return value;
  const pad = (n: number) => String(n).padStart(2, '0');
  return (
    `${date.getUTCFullYear()}-${pad(date.getUTCMonth() + 1)}-${pad(date.getUTCDate())} ` +
    `${pad(date.getUTCHours())}:${pad(date.getUTCMinutes())} UTC`
  );
}

/** Path of a Doc tab: /project/{projectId}/doc/{kind}/{id}?version={revision}. */
export function docPath(projectId: string, kind: string, id: string, version?: string): string {
  const base = `/project/${encodeURIComponent(projectId)}/doc/${kind}/${encodeURIComponent(id)}`;
  return version ? `${base}?version=${encodeURIComponent(version)}` : base;
}

/** Display name of a user reference. */
export function userName(user: { id?: string; name?: string | null } | null | undefined): string {
  return user?.name || user?.id || '—';
}

export class DocBuilder {
  private readonly blocks: HTMLElement[] = [];
  private readonly toc: DocTocItem[] = [];

  constructor(private readonly doc: Document = document) {}

  el<K extends keyof HTMLElementTagNameMap>(
    tag: K,
    className?: string,
    text?: string
  ): HTMLElementTagNameMap[K] {
    const node = this.doc.createElement(tag);
    if (className) node.className = className;
    if (text !== undefined) node.textContent = text;
    return node;
  }

  cover(kind: string, title: string, facts: [string, string][]): this {
    const cover = this.el('div', 'doc-cover');
    cover.appendChild(this.el('p', 'doc-kind', kind));
    cover.appendChild(this.el('h1', undefined, title || 'Untitled'));
    const list = this.el('dl');
    for (const [term, value] of facts)
      list.append(this.el('dt', undefined, term), this.el('dd', undefined, value || '—'));
    cover.appendChild(list);
    this.blocks.push(cover);
    return this;
  }

  section(key: string, label: string): this {
    const heading = this.el('h2', 'doc-section', label);
    heading.id = `doc-${key}`;
    this.toc.push({ id: heading.id, label });
    this.blocks.push(heading);
    return this;
  }

  private label(label: string | null): void {
    if (label) this.blocks.push(this.el('h3', 'doc-field', label));
  }

  private empty(): HTMLElement {
    return this.el('p', 'doc-empty', '—');
  }

  text(label: string | null, value: string | null | undefined): this {
    this.label(label);
    this.blocks.push(value ? this.el('p', undefined, value) : this.empty());
    return this;
  }

  markdown(label: string | null, html: string | null | undefined): this {
    this.label(label);
    const parts = htmlBlocks(html ?? '', this.doc);
    this.blocks.push(...(parts.length > 0 ? parts : [this.empty()]));
    return this;
  }

  list(label: string | null, items: string[]): this {
    this.label(label);
    if (items.length === 0) {
      this.blocks.push(this.empty());
      return this;
    }
    const list = this.el('ul');
    for (const item of items) list.appendChild(this.el('li', undefined, item));
    this.blocks.push(list);
    return this;
  }

  table(label: string | null, headers: string[], rows: string[][]): this {
    this.label(label);
    if (rows.length === 0) {
      this.blocks.push(this.empty());
      return this;
    }
    const table = this.el('table');
    const head = this.el('thead');
    const headRow = this.el('tr');
    for (const header of headers) headRow.appendChild(this.el('th', undefined, header));
    head.appendChild(headRow);
    const body = this.el('tbody');
    for (const row of rows) {
      const tr = this.el('tr');
      for (const cell of row) tr.appendChild(this.el('td', undefined, cell || '—'));
      body.appendChild(tr);
    }
    table.append(head, body);
    this.blocks.push(table);
    return this;
  }

  code(label: string | null, text: string | null | undefined, language = ''): this {
    this.label(label);
    if (!text) {
      this.blocks.push(this.empty());
      return this;
    }
    const pre = this.el('pre');
    const code = this.el('code', language ? `language-${language}` : undefined, text);
    pre.appendChild(code);
    this.blocks.push(pre);
    return this;
  }

  /** A block built elsewhere (for example an SVG figure). */
  raw(label: string | null, block: HTMLElement): this {
    this.label(label);
    this.blocks.push(block);
    return this;
  }

  build(): DocContent {
    return { blocks: [...this.blocks], toc: [...this.toc] };
  }
}
