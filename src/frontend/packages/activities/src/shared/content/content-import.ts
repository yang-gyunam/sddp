/**
 * Shared pieces of the content round trip (YAML / SDDP Markdown) used by every item kind:
 * the import tab path, format detection, preview text and downloads. Kind-specific mapping lives in
 * each kind's import adapter (`projects/import/`).
 */

export type ContentFormat = 'yaml' | 'markdown';

/** Original file bytes (BOM-aware on the server) or edited text. */
export type ContentBody = { text: string } | { contentBase64: string };

export interface ContentDecodeResult<TContent> {
  content: TContent;
  inputSchemaVersion: number;
  /** Non-blocking notes, e.g. ignored edits outside Markdown sections. */
  diagnostics?: string[];
}

/** One field of the import preview. */
export interface ImportRow {
  key: string;
  label: string;
  current: string;
  incoming: string;
  changed: boolean;
}

/** Path of the import tab for a saved item: `/project/{pid}/import/{kind}/{id}`. */
export function importPath(projectId: string, kind: string, id: string): string {
  return `/project/${encodeURIComponent(projectId)}/import/${kind}/${encodeURIComponent(id)}`;
}

/** Files go by extension; pasted text is Markdown when its first line is the front matter marker. */
export function contentFormat(source: { fileName: string } | { text: string }): ContentFormat {
  if ('fileName' in source) return /\.(md|markdown)$/i.test(source.fileName) ? 'markdown' : 'yaml';
  return /^(\uFEFF)?---\r?\n/.test(source.text) ? 'markdown' : 'yaml';
}

/** Preview text: empty values are labelled and carriage returns are made visible. */
export function previewText(value: string): string {
  return value.length === 0 ? '(empty)' : value.replace(/\r/g, '␍');
}

/** Rows for the given field pairs, marking exactly the ones that differ. */
export function importRows(
  pairs: [key: string, label: string, current: string, incoming: string][]
) {
  return pairs.map(([key, label, current, incoming]): ImportRow => ({
    key,
    label,
    current,
    incoming,
    changed: current !== incoming,
  }));
}

/** Download name `{code}.{kind}.{yaml|md}`, limited to safe file name characters. */
export function contentFileName(code: string, kind: string, format: ContentFormat): string {
  const safe = code
    .trim()
    .replace(/[^A-Za-z0-9._-]+/g, '_')
    .replace(/^[._]+/, '');
  return `${safe || kind}.${kind}.${format === 'markdown' ? 'md' : 'yaml'}`;
}

/** Hand the text to the browser as a file download. */
export function downloadText(text: string, fileName: string, format: ContentFormat): void {
  const type =
    format === 'markdown' ? 'text/markdown;charset=utf-8' : 'application/yaml;charset=utf-8';
  const url = URL.createObjectURL(new Blob([text], { type }));
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.click();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}
