import type { ContentBody, ContentDecodeResult, ContentFormat, ImportRow } from './content-import';

export interface ImportContext {
  tenantId: string;
  projectId: string;
}

/** The saved item an import is previewed against. */
export interface ImportTarget {
  id: string;
  code: string;
  version: string;
  versionLabel?: string;
  /** Additional concurrency check for kinds that can change without a new version. */
  updatedAt?: string;
  /** Whether the item may be updated now (for example only Draft items). */
  editable: boolean;
}

export interface ImportApplied<TItem> {
  item: TItem;
  /** Shown when part of the apply did not take effect (the rest was saved). */
  warning?: string;
}

/**
 * Kind-specific half of the import tab. The tab owns the flow (paste, decode, preview, apply,
 * tab state); the adapter reads and maps the item through the kind's existing APIs.
 */
export interface ImportAdapter<TItem, TContent> {
  /** Singular noun used in messages ("spec", "requirement"). */
  noun: string;
  /** File name kind: `{code}.{fileKind}.yaml`. */
  fileKind: string;
  /** Shown when the item is not editable. */
  notEditable: string;
  load(ctx: ImportContext, id: string): Promise<TItem>;
  /** Look up the current item after a conflict, for kinds that issue new ids on update. */
  reload?(ctx: ImportContext, item: TItem): Promise<TItem>;
  /** Identifies version conflicts when the write API also uses 409 for other conditions. */
  versionConflictCode?: string;
  target(item: TItem): ImportTarget;
  decode(
    ctx: ImportContext,
    format: ContentFormat,
    body: ContentBody
  ): Promise<ContentDecodeResult<TContent>>;
  /** The saved item as a file of the given format. */
  encode(ctx: ImportContext, format: ContentFormat, item: TItem): Promise<string>;
  rows(item: TItem, content: TContent): ImportRow[];
  diagnostics(decoded: ContentDecodeResult<TContent>, item: TItem): string[];
  /** Save the file values exactly. Throws ApiRequestError 409 when the version moved on. */
  apply(
    ctx: ImportContext,
    item: TItem,
    content: TContent,
    expectedVersion: string,
    expectedUpdatedAt?: string
  ): Promise<ImportApplied<TItem>>;
}
