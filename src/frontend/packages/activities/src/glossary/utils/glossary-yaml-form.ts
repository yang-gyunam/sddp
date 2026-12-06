import {
  GLOSSARY_CONTENT_SCHEMA_VERSION,
  type GlossaryContentFields,
  type GlossaryContentModel,
  type GlossaryTermDetail,
  type UpdateGlossaryTermRequest,
} from '../types';
import type { ContentDecodeResult } from '../../shared/content/content-import';

export interface GlossaryFormValues extends GlossaryContentFields {
  term: string;
}

export function glossaryFormValues(term?: GlossaryTermDetail | null): GlossaryFormValues {
  return {
    term: term?.term ?? '',
    definition: term?.definition ?? '',
    category: term?.category ?? 'Business',
    source: term?.source ?? '',
    synonyms: term?.synonyms ?? '',
    abbreviation: term?.abbreviation ?? '',
    usageExamples: [...(term?.usageExamples ?? [])],
    relatedTermIds: [...(term?.relatedTermIds ?? [])],
    sourceSpecId: term?.sourceSpecId ?? '',
    sourceConversationId: term?.sourceConversationId ?? '',
    sourceRequirementId: term?.sourceRequirementId ?? '',
    ownerUserId: term?.owner?.id ?? '',
  };
}

export function glossaryFormToContent(
  values: GlossaryFormValues,
  saved?: GlossaryTermDetail | null
): GlossaryContentModel {
  const { term, ...fields } = values;
  return {
    schemaVersion: GLOSSARY_CONTENT_SCHEMA_VERSION,
    kind: 'sddp.glossary',
    source: saved
      ? { term: saved.term, termId: saved.id, version: saved.version, status: saved.status }
      : { term },
    fields: {
      ...fields,
      usageExamples: [...fields.usageExamples],
      relatedTermIds: [...fields.relatedTermIds],
    },
  };
}

export function glossaryContentDiagnostics(
  decoded: ContentDecodeResult<GlossaryContentModel>,
  saved?: GlossaryTermDetail | null
): string[] {
  const { source } = decoded.content;
  const diagnostics = [...(decoded.diagnostics ?? [])];
  if (decoded.inputSchemaVersion < GLOSSARY_CONTENT_SCHEMA_VERSION) {
    diagnostics.push(
      `Promoted from schemaVersion ${decoded.inputSchemaVersion} to ${GLOSSARY_CONTENT_SCHEMA_VERSION}.`
    );
  }
  if (saved) {
    if (source.termId && source.termId !== saved.id) {
      diagnostics.push(`Exported from another glossary record (${source.term || source.termId}).`);
    }
    if (source.version && source.version !== saved.version) {
      diagnostics.push(
        `Exported from version ${source.version}; this term is at version ${saved.version}.`
      );
    }
    if (source.term !== saved.term) {
      diagnostics.push(
        `The saved term name stays "${saved.term}". The name "${source.term}" in the file is ignored.`
      );
    }
  } else if (source.termId) {
    diagnostics.push(
      `Exported from the saved term "${source.term}"; check the name before creating a new term.`
    );
  }
  return diagnostics;
}

export function glossaryContentToForm(
  content: GlossaryContentModel,
  saved?: GlossaryTermDetail | null
): GlossaryFormValues {
  return {
    ...content.fields,
    term: saved?.term ?? content.source.term,
    usageExamples: [...content.fields.usageExamples],
    relatedTermIds: [...content.fields.relatedTermIds],
  };
}

export function hasGlossaryFormContent(values: GlossaryFormValues): boolean {
  const { category, ...data } = values;
  return category !== 'Business' || Object.values(data).some((value) => value.length > 0);
}

/** Keep the form's normal trimming, while sending explicit values for cleared fields. */
export function glossaryEditRequest(
  values: GlossaryFormValues,
  saved: GlossaryTermDetail
): UpdateGlossaryTermRequest {
  const old = glossaryFormValues(saved);
  const optional = (before: string, after: string) => (before || after ? after.trim() : undefined);
  return {
    definition: values.definition.trim(),
    category: values.category,
    source: optional(old.source, values.source),
    synonyms: optional(old.synonyms, values.synonyms),
    abbreviation: optional(old.abbreviation, values.abbreviation),
    usageExamples:
      old.usageExamples.length || values.usageExamples.length ? values.usageExamples : undefined,
    relatedTermIds:
      old.relatedTermIds.length || values.relatedTermIds.length ? values.relatedTermIds : undefined,
    sourceSpecId: optional(old.sourceSpecId, values.sourceSpecId),
    sourceConversationId: optional(old.sourceConversationId, values.sourceConversationId),
    sourceRequirementId: optional(old.sourceRequirementId, values.sourceRequirementId),
    ownerUserId: optional(old.ownerUserId, values.ownerUserId),
    expectedVersion: saved.version,
    expectedUpdatedAt: saved.updatedAt,
  };
}
