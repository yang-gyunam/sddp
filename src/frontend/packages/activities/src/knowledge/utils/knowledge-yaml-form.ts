import type { ContentDecodeResult } from '../../shared/content/content-import';
import type { KnowledgePage } from '../types';
import type { KnowledgeContent, KnowledgeContentFields } from '../types/knowledge-content';

export function knowledgeFields(page: KnowledgePage): KnowledgeContentFields {
  return { title: page.title, slug: page.slug, tags: [...page.tags], content: page.content };
}

export function knowledgeContent(
  fields: KnowledgeContentFields,
  page?: KnowledgePage | null
): KnowledgeContent {
  return {
    schemaVersion: 1,
    kind: 'sddp.knowledge',
    source: page ? { pageId: page.id, revision: page.revision } : {},
    fields,
  };
}

export function knowledgeContentDiagnostics(
  decoded: ContentDecodeResult<KnowledgeContent>,
  page?: KnowledgePage | null
): string[] {
  const diagnostics = [...(decoded.diagnostics ?? [])];
  const { pageId, revision } = decoded.content.source;
  if (pageId && pageId.toLowerCase() !== page?.id.toLowerCase()) {
    diagnostics.push(`This file was exported from page ${pageId}.`);
  } else if (page && revision && revision !== page.revision) {
    diagnostics.push(
      `This file was exported at revision ${revision}. The page is at revision ${page.revision}.`
    );
  }
  return diagnostics;
}
