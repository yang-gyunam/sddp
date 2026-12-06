import type { JSONContent } from '@tiptap/core';

export interface KnowledgeContentFields {
  title: string;
  slug: string;
  tags: string[];
  content: JSONContent;
}

export interface KnowledgeContent {
  schemaVersion: 1;
  kind: 'sddp.knowledge';
  source: { pageId?: string | null; revision?: number | null };
  fields: KnowledgeContentFields;
}
