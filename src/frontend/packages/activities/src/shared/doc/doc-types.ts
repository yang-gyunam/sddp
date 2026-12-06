/** A Doc section heading listed in the screen-only table of contents. */
export interface DocTocItem {
  id: string;
  label: string;
}

/** Blocks to paginate, in reading order, and the sections they contain. */
export interface DocContent {
  blocks: HTMLElement[];
  toc: DocTocItem[];
}

/** What a Doc loader returns for one item. */
export interface LoadedDoc {
  /** Document type shown on the cover and in the header, e.g. "Requirement". */
  kindLabel: string;
  code: string;
  title: string;
  /** The revision actually shown, compared with the requested `?version=`. */
  revision: string;
  /** Human form of a revision, e.g. "v1.4.2", "revision 5", "commit 1a2b3c4". */
  describeRevision: (revision: string) => string;
  /** Added to the screen notice when the requested revision cannot be shown. */
  staleNote?: string;
  footer: string;
  buildKey: string;
  content: () => DocContent;
}

export interface DocLoadContext {
  tenantId: string;
  projectId: string;
  id: string;
  /** The requested revision; loaders with stored history load it, others show the current item. */
  version: string;
  query: Record<string, string>;
}

export type DocLoader = (context: DocLoadContext) => Promise<LoadedDoc>;
