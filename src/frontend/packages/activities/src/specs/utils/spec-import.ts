/**
 * Import preview and apply for a saved spec. The preview compares the decoded file with the spec
 * the user is looking at; applying sends the file's strings exactly (no form trimming).
 */
import {
  SPEC_CONTENT_SCHEMA_VERSION,
  type SpecAcceptanceCondition,
  type SpecContentDecodeResult,
  type SpecContentModel,
  type SpecDetail,
  type UpdateSpecRequest,
} from '../types';
import {
  decodeSpecMarkdown,
  decodeSpecYaml,
  encodeSpecMarkdown,
  encodeSpecYaml,
  getSpecById,
  updateSpec,
} from '../services/SpecService';
import {
  importPath,
  importRows,
  type ContentBody,
  type ImportRow,
} from '../../shared/content/content-import';
import type { ImportAdapter } from '../../shared/content/import-types';

/** Window event sent after an import is applied, so open views of the same spec can refresh. */
export const SPEC_UPDATED_EVENT = 'sddp:spec-updated';

const SOURCE_CHECK = '# sddp:require-matching-source';
type SpecImportDecodeResult = SpecContentDecodeResult & { requireMatchingSource?: boolean };

/** Detect the first-line directive in text or the server's supported BOM encodings. */
export function requiresMatchingSpecSource(body: ContentBody): boolean {
  if ('text' in body)
    return body.text.replace(/^\uFEFF/, '').split(/[\r\n]/, 1)[0] === SOURCE_CHECK;

  const bytes = atob(body.contentBase64.slice(0, 192));
  const encodings = [
    ['\xFF\xFE\x00\x00', 4, 0],
    ['\x00\x00\xFE\xFF', 4, 3],
    ['\xFF\xFE', 2, 0],
    ['\xFE\xFF', 2, 1],
    ['\xEF\xBB\xBF', 1, 0],
    ['', 1, 0],
  ] as const;
  const [bom, width, offset] = encodings.find(([prefix]) => bytes.startsWith(prefix))!;
  const line = Array.from(SOURCE_CHECK, (char) => {
    return '\0'.repeat(offset) + char + '\0'.repeat(width - 1 - offset);
  }).join('');
  const next = bom.length + line.length;
  return (
    bytes.startsWith(line, bom.length) &&
    (bytes.length === next || ['\r', '\n'].some((end) => bytes[next + offset] === end))
  );
}

export interface SpecUpdatedDetail {
  projectId: string;
  spec: SpecDetail;
}

/** Path of the import tab for a saved spec. */
export function specImportPath(projectId: string, specId: string): string {
  return importPath(projectId, 'specs', specId);
}

/** Owners as the server stores them: comma-split, trimmed, empty and case-insensitive duplicates removed. */
export function normalizeOwners(entries: string[]): string[] {
  const seen = new Set<string>();
  const result: string[] = [];
  for (const entry of entries.flatMap((value) => value.split(','))) {
    const value = entry.trim();
    if (!value || seen.has(value.toLowerCase())) continue;
    seen.add(value.toLowerCase());
    result.push(value);
  }
  return result;
}

function conditionText(conditions: SpecAcceptanceCondition[] | undefined): string {
  return (conditions ?? [])
    .map((c) =>
      [
        `${c.ruleId} = ${c.expected}`,
        `quote @${c.start}: ${c.quote}`,
        `declaration: ${c.declarationIdentity}`,
        c.test ? `test: ${c.test.target} ${c.test.name}` : null,
        `id: ${c.id}`,
      ]
        .filter(Boolean)
        .join('\n')
    )
    .join('\n\n');
}

/** Field-by-field comparison of the current spec and the decoded file. */
export function specImportRows(current: SpecDetail, content: SpecContentModel): ImportRow[] {
  const f = content.fields;
  const pairs: [string, string, string, string][] = [
    ['title', 'Title', current.title ?? '', f.title],
    ['description', 'Description', current.description ?? '', f.description],
    ['decision', 'Decision', current.decision ?? '', f.decision],
    ['context', 'Context', current.context ?? '', f.context],
    ['scope', 'Scope', current.scope ?? '', f.scope],
    ['outOfScope', 'Out of Scope', current.outOfScope ?? '', f.outOfScope],
    ['definitions', 'Definitions', current.definitions ?? '', f.definitions],
    [
      'acceptanceCriteria',
      'Acceptance Criteria',
      current.acceptanceCriteria ?? '',
      f.acceptanceCriteria,
    ],
    [
      'acceptanceConditions',
      'Acceptance Conditions',
      conditionText(current.acceptanceConditions),
      conditionText(f.acceptanceConditions),
    ],
    [
      'owners',
      'Owners',
      normalizeOwners((current.owners ?? '').split(',')).join('\n'),
      normalizeOwners(f.owners).join('\n'),
    ],
    ['reviewTrigger', 'Review Trigger', current.reviewTrigger ?? '', f.reviewTrigger],
    ['requirementId', 'Source Requirement', current.requirementId ?? '', f.requirementId],
    [
      'bornFromConversationId',
      'Source Conversation',
      current.bornFromConversationId ?? '',
      f.bornFromConversationId,
    ],
  ];
  return importRows(pairs);
}

/** Non-blocking notes shown above the preview. */
export function specImportDiagnostics(
  decoded: SpecImportDecodeResult,
  current: SpecDetail
): string[] {
  const { source } = decoded.content;
  if (
    decoded.requireMatchingSource &&
    (source.specId !== current.id || source.version !== current.version)
  ) {
    throw new Error(
      'This YAML requires the original spec and version. Request a new proposal from the current Draft.'
    );
  }
  const diagnostics = [...(decoded.diagnostics ?? [])];
  if (decoded.inputSchemaVersion < SPEC_CONTENT_SCHEMA_VERSION) {
    diagnostics.push(
      `Promoted from schemaVersion ${decoded.inputSchemaVersion} to ${SPEC_CONTENT_SCHEMA_VERSION}.`
    );
  }
  if (source.specId && source.specId !== current.id) {
    diagnostics.push(`Exported from another spec (${source.code || source.specId}).`);
  }
  if (source.version && source.version !== current.version) {
    diagnostics.push(
      `Exported from version ${source.version}; this spec is at version ${current.version}.`
    );
  }
  if (source.code && source.code !== current.code) {
    diagnostics.push(
      `Code ${source.code} is not applied; the code of a saved spec does not change.`
    );
  }
  return diagnostics;
}

/** The save request: the file's strings exactly, with the version the preview was made against. */
export function specImportRequest(
  content: SpecContentModel,
  expectedVersion: string
): UpdateSpecRequest {
  const f = content.fields;
  return {
    title: f.title,
    description: f.description,
    decision: f.decision,
    context: f.context,
    scope: f.scope,
    outOfScope: f.outOfScope,
    definitions: f.definitions,
    acceptanceCriteria: f.acceptanceCriteria,
    acceptanceConditions: f.acceptanceConditions.map((c) => ({
      ...c,
      test: c.test ? { ...c.test } : undefined,
    })),
    expectedVersion,
    owners: normalizeOwners(f.owners).join(','),
    reviewTrigger: f.reviewTrigger,
    requirementId: f.requirementId || undefined,
    bornFromConversationId: f.bornFromConversationId || undefined,
  };
}

/** The saved spec as content, for exporting it from the import tab. */
export function specDetailToContent(spec: SpecDetail): SpecContentModel {
  return {
    schemaVersion: SPEC_CONTENT_SCHEMA_VERSION,
    kind: 'sddp.spec',
    source: { code: spec.code, specId: spec.id, version: spec.version, status: spec.status },
    fields: {
      title: spec.title ?? '',
      description: spec.description ?? '',
      decision: spec.decision ?? '',
      context: spec.context ?? '',
      scope: spec.scope ?? '',
      outOfScope: spec.outOfScope ?? '',
      definitions: spec.definitions ?? '',
      acceptanceCriteria: spec.acceptanceCriteria ?? '',
      acceptanceConditions: (spec.acceptanceConditions ?? []).map((c) => ({
        ...c,
        test: c.test ? { ...c.test } : undefined,
      })),
      owners: normalizeOwners((spec.owners ?? '').split(',')),
      reviewTrigger: spec.reviewTrigger ?? '',
      requirementId: spec.requirementId ?? '',
      bornFromConversationId: spec.bornFromConversationId ?? '',
    },
  };
}

/** Import tab adapter for specs (§4.6.1). */
export const specImportAdapter: ImportAdapter<SpecDetail, SpecContentModel> = {
  noun: 'spec',
  fileKind: 'spec',
  notEditable: 'Only Draft specs can be updated. Create a new version, then import into it.',
  load: (ctx, id) => getSpecById(ctx.tenantId, ctx.projectId, id),
  target: (spec) => ({
    id: spec.id,
    code: spec.code,
    version: spec.version,
    editable: spec.status === 'Draft',
  }),
  decode: async (ctx, format, body): Promise<SpecImportDecodeResult> => {
    if (format === 'markdown') return decodeSpecMarkdown(ctx.tenantId, ctx.projectId, body);
    const decoded = await decodeSpecYaml(ctx.tenantId, ctx.projectId, body);
    return { ...decoded, requireMatchingSource: requiresMatchingSpecSource(body) };
  },
  encode: async (ctx, format, spec) =>
    (format === 'markdown'
      ? await encodeSpecMarkdown(ctx.tenantId, ctx.projectId, specDetailToContent(spec))
      : await encodeSpecYaml(ctx.tenantId, ctx.projectId, specDetailToContent(spec))
    ).text,
  rows: specImportRows,
  diagnostics: specImportDiagnostics,
  apply: async (ctx, spec, content, expectedVersion) => {
    const detail = await updateSpec(
      ctx.tenantId,
      ctx.projectId,
      spec.id,
      specImportRequest(content, expectedVersion)
    );
    window.dispatchEvent(
      new CustomEvent<SpecUpdatedDetail>(SPEC_UPDATED_EVENT, {
        detail: { projectId: ctx.projectId, spec: detail },
      })
    );
    return { item: detail };
  },
};
