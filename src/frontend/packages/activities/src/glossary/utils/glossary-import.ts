import type { GlossaryContentModel, GlossaryTermDetail, UpdateGlossaryTermRequest } from '../types';
import {
  decodeGlossaryContent,
  encodeGlossaryContent,
  getTermById,
  getTermByTerm,
  updateTerm,
} from '../services/GlossaryService';
import { importRows } from '../../shared/content/content-import';
import type { ImportAdapter } from '../../shared/content/import-types';
import {
  glossaryContentDiagnostics,
  glossaryFormToContent,
  glossaryFormValues,
} from './glossary-yaml-form';

export const GLOSSARY_UPDATED_EVENT = 'sddp:glossary-updated';

export interface GlossaryUpdatedDetail {
  projectId: string;
  previousId: string;
  term: GlossaryTermDetail;
}

function savedContent(term: GlossaryTermDetail): GlossaryContentModel {
  return glossaryFormToContent(glossaryFormValues(term), term);
}

export function glossaryImportRows(term: GlossaryTermDetail, content: GlossaryContentModel) {
  const before = savedContent(term).fields;
  const after = content.fields;
  return importRows([
    ['definition', 'Definition', before.definition, after.definition],
    ['category', 'Category', before.category, after.category],
    ['synonyms', 'Synonyms', before.synonyms, after.synonyms],
    ['abbreviation', 'Abbreviation', before.abbreviation, after.abbreviation],
    [
      'usageExamples',
      'Usage Examples',
      JSON.stringify(before.usageExamples),
      JSON.stringify(after.usageExamples),
    ],
    [
      'relatedTermIds',
      'Related Terms',
      JSON.stringify(before.relatedTermIds),
      JSON.stringify(after.relatedTermIds),
    ],
    ['source', 'Source', before.source, after.source],
    ['sourceSpecId', 'Source Specification', before.sourceSpecId, after.sourceSpecId],
    [
      'sourceConversationId',
      'Source Conversation',
      before.sourceConversationId,
      after.sourceConversationId,
    ],
    [
      'sourceRequirementId',
      'Source Requirement',
      before.sourceRequirementId,
      after.sourceRequirementId,
    ],
    ['ownerUserId', 'Owner', before.ownerUserId, after.ownerUserId],
  ]);
}

export function glossaryImportRequest(
  content: GlossaryContentModel,
  expectedVersion: string,
  expectedUpdatedAt: string
): UpdateGlossaryTermRequest {
  return { ...content.fields, expectedVersion, expectedUpdatedAt };
}

export const glossaryImportAdapter: ImportAdapter<GlossaryTermDetail, GlossaryContentModel> = {
  noun: 'glossary term',
  fileKind: 'glossary',
  notEditable: 'Only the current Draft version of a glossary term can be updated.',
  load: (ctx, id) => getTermById(ctx.tenantId, ctx.projectId, id),
  reload: (ctx, term) => getTermByTerm(ctx.tenantId, ctx.projectId, term.term),
  target: (term) => ({
    id: term.id,
    code: term.term,
    version: term.version,
    updatedAt: term.updatedAt,
    editable: term.status === 'Draft' && !term.validTo,
  }),
  decode: (ctx, format, body) => decodeGlossaryContent(ctx.tenantId, ctx.projectId, format, body),
  encode: async (ctx, format, term) =>
    (await encodeGlossaryContent(ctx.tenantId, ctx.projectId, format, savedContent(term))).text,
  rows: glossaryImportRows,
  diagnostics: glossaryContentDiagnostics,
  apply: async (ctx, term, content, expectedVersion, expectedUpdatedAt) => {
    if (!expectedUpdatedAt) throw new Error('Reload the glossary term before applying the import.');
    const saved = await updateTerm(
      ctx.tenantId,
      ctx.projectId,
      term.id,
      glossaryImportRequest(content, expectedVersion, expectedUpdatedAt)
    );
    window.dispatchEvent(
      new CustomEvent<GlossaryUpdatedDetail>(GLOSSARY_UPDATED_EVENT, {
        detail: { projectId: ctx.projectId, previousId: term.id, term: saved },
      })
    );
    return { item: saved };
  },
};
