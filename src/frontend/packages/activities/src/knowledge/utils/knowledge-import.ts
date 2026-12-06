import { importRows } from '../../shared/content/content-import';
import type { ImportAdapter } from '../../shared/content/import-types';
import { getProjectCapabilities } from '../../shared/state/projectCapabilities';
import {
  decodeKnowledgeContent,
  encodeKnowledgeContent,
  getKnowledgePage,
  updateKnowledgePage,
} from '../services/KnowledgeService';
import type { KnowledgePage } from '../types';
import type { KnowledgeContent } from '../types/knowledge-content';
import {
  knowledgeContent,
  knowledgeContentDiagnostics,
  knowledgeFields,
} from './knowledge-yaml-form';

export const KNOWLEDGE_UPDATED_EVENT = 'sddp:knowledge-updated';

interface KnowledgeImportTarget {
  page: KnowledgePage;
  canUpdate: boolean;
}

function stableJson(value: unknown): string {
  return JSON.stringify(
    value,
    (_key, item: unknown) => {
      if (item && typeof item === 'object' && !Array.isArray(item)) {
        return Object.fromEntries(
          Object.entries(item).sort(([a], [b]) => (a < b ? -1 : a === b ? 0 : 1))
        );
      }
      return item;
    },
    2
  );
}

export const knowledgeImportAdapter: ImportAdapter<KnowledgeImportTarget, KnowledgeContent> = {
  noun: 'Knowledge page',
  fileKind: 'knowledge',
  notEditable: 'You need permission to update this page, and the page must be active.',
  versionConflictCode: 'KNOWLEDGE_PAGE_EDIT_CONFLICT',
  async load(ctx, id) {
    const [page, access] = await Promise.all([
      getKnowledgePage(ctx.projectId, id, true),
      getProjectCapabilities(ctx.projectId, ctx.tenantId),
    ]);
    if (
      page.tenantId !== ctx.tenantId ||
      page.projectId !== ctx.projectId ||
      access.tenantId !== ctx.tenantId ||
      access.projectId !== ctx.projectId ||
      !access.permissions.includes('knowledge:read')
    )
      throw new Error('This Knowledge page is unavailable in this project.');
    return { page, canUpdate: access.canWrite && access.permissions.includes('knowledge:update') };
  },
  target: ({ page, canUpdate }) => ({
    id: page.id,
    code: page.slug,
    version: String(page.revision),
    versionLabel: 'r' + page.revision,
    editable: canUpdate && page.status !== 'Archived',
  }),
  decode: (ctx, format, body) => decodeKnowledgeContent(ctx.tenantId, ctx.projectId, format, body),
  encode: async (ctx, format, { page }) =>
    (
      await encodeKnowledgeContent(
        ctx.tenantId,
        ctx.projectId,
        format,
        knowledgeContent(knowledgeFields(page), page)
      )
    ).text,
  rows: ({ page }, { fields }) =>
    importRows([
      ['title', 'Title', page.title, fields.title],
      ['slug', 'Slug', page.slug, fields.slug],
      ['tags', 'Tags', stableJson(page.tags), stableJson(fields.tags)],
      ['content', 'Page content', stableJson(page.content), stableJson(fields.content)],
    ]),
  diagnostics: (decoded, { page }) => knowledgeContentDiagnostics(decoded, page),
  async apply(ctx, { page, canUpdate }, { fields }, expectedVersion) {
    const revision = Number(expectedVersion);
    if (!Number.isSafeInteger(revision) || revision <= 0)
      throw new Error('Reload the Knowledge page before applying the import.');
    const saved = await updateKnowledgePage(ctx.projectId, page.id, revision, fields);
    window.dispatchEvent(
      new CustomEvent<KnowledgePage>(KNOWLEDGE_UPDATED_EVENT, { detail: saved })
    );
    return { item: { page: saved, canUpdate } };
  },
};
