/**
 * Import preview and apply for a saved requirement (spec-format-0100-design §4.7). Applying sends
 * the file's strings exactly with the previewed version, then links or unlinks the conversation
 * through its own API when it changed (two calls, not atomic).
 */
import {
  REQUIREMENT_CONTENT_SCHEMA_VERSION,
  type RequirementContentModel,
  type RequirementDetail,
  type UpdateRequirementRequest,
} from '../types';
import {
  decodeRequirementContent,
  encodeRequirementContent,
  getRequirementById,
  linkConversation,
  unlinkConversation,
  updateRequirement,
} from '../services/RequirementService';
import {
  importRows,
  type ContentDecodeResult,
  type ImportRow,
} from '../../shared/content/content-import';
import type { ImportAdapter } from '../../shared/content/import-types';

/** Window event sent after an import is applied, so open views of the same requirement can refresh. */
export const REQUIREMENT_UPDATED_EVENT = 'sddp:requirement-updated';

export interface RequirementUpdatedDetail {
  projectId: string;
  requirement: RequirementDetail;
}

/** The saved requirement as content (export, and the "current" side of the preview). */
export function requirementDetailToContent(detail: RequirementDetail): RequirementContentModel {
  return {
    schemaVersion: REQUIREMENT_CONTENT_SCHEMA_VERSION,
    kind: 'sddp.requirement',
    source: {
      code: detail.code,
      requirementId: detail.id,
      version: detail.version,
      status: detail.status,
      level: detail.level,
    },
    fields: {
      title: detail.title ?? '',
      description: detail.description ?? '',
      priority: detail.priority,
      ownerUserId: detail.owner?.id ?? '',
      conversationId: detail.conversationId ?? '',
      parentId: detail.parentId ?? '',
    },
  };
}

/** Field-by-field comparison of the current requirement and the decoded file. */
export function requirementImportRows(
  current: RequirementDetail,
  content: RequirementContentModel
): ImportRow[] {
  const before = requirementDetailToContent(current).fields;
  const after = content.fields;
  return importRows([
    ['title', 'Title', before.title, after.title],
    ['description', 'Description', before.description, after.description],
    ['priority', 'Priority', before.priority, after.priority],
    ['ownerUserId', 'Owner', before.ownerUserId, after.ownerUserId],
    ['conversationId', 'Source Conversation', before.conversationId, after.conversationId],
    ['parentId', 'Parent Requirement', before.parentId, after.parentId],
  ]);
}

/** Non-blocking notes shown above the preview. */
export function requirementImportDiagnostics(
  decoded: ContentDecodeResult<RequirementContentModel>,
  current: RequirementDetail
): string[] {
  const { source } = decoded.content;
  const diagnostics = [...(decoded.diagnostics ?? [])];
  if (decoded.inputSchemaVersion < REQUIREMENT_CONTENT_SCHEMA_VERSION) {
    diagnostics.push(
      `Promoted from schemaVersion ${decoded.inputSchemaVersion} to ${REQUIREMENT_CONTENT_SCHEMA_VERSION}.`
    );
  }
  if (source.requirementId && source.requirementId !== current.id) {
    diagnostics.push(`Exported from another requirement (${source.code || source.requirementId}).`);
  }
  if (source.version && source.version !== current.version) {
    diagnostics.push(
      `Exported from version ${source.version}; this requirement is at version ${current.version}.`
    );
  }
  if (source.code && source.code !== current.code) {
    diagnostics.push(
      `Code ${source.code} is not applied; the code of a saved requirement does not change.`
    );
  }
  if (source.level && source.level !== current.level) {
    diagnostics.push(
      `Exported at level ${source.level}; this requirement is level ${current.level}. The level is not applied.`
    );
  }
  return diagnostics;
}

/** The save request: the file's strings exactly; "" clears the parent and the owner. */
export function requirementImportRequest(
  content: RequirementContentModel,
  expectedVersion: string,
  expectedUpdatedAt: string
): UpdateRequirementRequest {
  const f = content.fields;
  return {
    title: f.title,
    description: f.description,
    priority: f.priority,
    parentId: f.parentId,
    ownerUserId: f.ownerUserId,
    expectedVersion,
    expectedUpdatedAt,
  };
}

/** Import tab adapter for requirements. */
export const requirementImportAdapter: ImportAdapter<RequirementDetail, RequirementContentModel> = {
  noun: 'requirement',
  fileKind: 'requirement',
  notEditable: 'Only Draft requirements can be updated.',
  load: (ctx, id) => getRequirementById(ctx.tenantId, ctx.projectId, id),
  target: (requirement) => ({
    id: requirement.id,
    code: requirement.code,
    version: requirement.version,
    updatedAt: requirement.updatedAt,
    editable: requirement.status === 'Draft',
  }),
  decode: (ctx, format, body) =>
    decodeRequirementContent(ctx.tenantId, ctx.projectId, format, body),
  encode: async (ctx, format, requirement) =>
    (
      await encodeRequirementContent(
        ctx.tenantId,
        ctx.projectId,
        format,
        requirementDetailToContent(requirement)
      )
    ).text,
  rows: requirementImportRows,
  diagnostics: requirementImportDiagnostics,
  apply: async (ctx, requirement, content, expectedVersion, expectedUpdatedAt) => {
    let detail = await updateRequirement(
      ctx.tenantId,
      ctx.projectId,
      requirement.id,
      requirementImportRequest(content, expectedVersion, expectedUpdatedAt ?? requirement.updatedAt)
    );
    let warning: string | undefined;
    const conversationId = content.fields.conversationId;
    if ((detail.conversationId ?? '') !== conversationId) {
      try {
        if (conversationId) {
          await linkConversation(ctx.tenantId, ctx.projectId, detail.id, {
            conversationId,
            expectedUpdatedAt: detail.updatedAt,
          });
        } else {
          await unlinkConversation(ctx.tenantId, ctx.projectId, detail.id, detail.updatedAt);
        }
      } catch (e) {
        warning = `The fields were saved. The source conversation change failed: ${
          e instanceof Error ? e.message : 'the request failed'
        }`;
      }
      try {
        detail = await getRequirementById(ctx.tenantId, ctx.projectId, detail.id);
      } catch {
        warning = [warning, 'Close and reopen this tab to refresh the saved requirement.']
          .filter(Boolean)
          .join(' ');
      }
    }
    window.dispatchEvent(
      new CustomEvent<RequirementUpdatedDetail>(REQUIREMENT_UPDATED_EVENT, {
        detail: { projectId: ctx.projectId, requirement: detail },
      })
    );
    return { item: detail, warning };
  },
};
