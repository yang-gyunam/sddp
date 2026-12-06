/**
 * Requirement Form ↔ content model mapping for YAML import/export (spec-format-0100-design §4.7).
 * Filling the form keeps every string exactly as decoded; saving still goes through the form's own
 * save rules (trimmed strings), so a filled form saves what the same typed values would.
 */
import {
  REQUIREMENT_CONTENT_SCHEMA_VERSION,
  type RequirementContentDecodeResult,
  type RequirementContentModel,
  type RequirementContentSource,
  type RequirementLevel,
  type RequirementPriority,
  type RequirementStatus,
} from '../types';
import { contentFileName } from '../../shared/content/content-import';

/** Raw form state, before the save rules apply. */
export interface RequirementFormValues {
  code: string;
  title: string;
  description: string;
  priority: RequirementPriority;
  parentId: string;
  ownerUserId: string;
  conversationId: string;
}

/** The requirement the form belongs to. Only edit forms have server-owned identity. */
export interface RequirementFormIdentity {
  mode: 'create' | 'edit';
  id?: string;
  code?: string;
  version?: string;
  status?: RequirementStatus;
  level?: RequirementLevel;
}

/** Whether filling the form would replace something the user already has in it. */
export function hasRequirementFormContent(
  values: RequirementFormValues,
  identity: RequirementFormIdentity
): boolean {
  const strings = [
    values.title,
    values.description,
    values.parentId,
    values.ownerUserId,
    values.conversationId,
  ];
  if (identity.mode === 'create') strings.push(values.code);
  return strings.some((value) => value.length > 0) || values.priority !== 'Medium';
}

/** Current form state as content for the encoder. */
export function requirementFormToContent(
  values: RequirementFormValues,
  identity: RequirementFormIdentity
): RequirementContentModel {
  const source: RequirementContentSource = {
    code: identity.mode === 'edit' ? (identity.code ?? values.code) : values.code,
  };
  if (identity.mode === 'edit') {
    if (identity.id) source.requirementId = identity.id;
    if (identity.version) source.version = identity.version;
    if (identity.status) source.status = identity.status;
    if (identity.level) source.level = identity.level;
  }
  return {
    schemaVersion: REQUIREMENT_CONTENT_SCHEMA_VERSION,
    kind: 'sddp.requirement',
    source,
    fields: {
      title: values.title,
      description: values.description,
      priority: values.priority,
      ownerUserId: values.ownerUserId,
      conversationId: values.conversationId,
      parentId: values.parentId,
    },
  };
}

export interface RequirementFormFill {
  values: RequirementFormValues;
  diagnostics: string[];
}

/** Form state from decoded content, with non-blocking diagnostics. Nothing is saved. */
export function requirementContentToForm(
  decoded: RequirementContentDecodeResult,
  identity: RequirementFormIdentity,
  current: RequirementFormValues
): RequirementFormFill {
  const { content, inputSchemaVersion } = decoded;
  const { source, fields } = content;
  const diagnostics: string[] = [...(decoded.diagnostics ?? [])];

  if (inputSchemaVersion < REQUIREMENT_CONTENT_SCHEMA_VERSION) {
    diagnostics.push(
      `Promoted from schemaVersion ${inputSchemaVersion} to ${REQUIREMENT_CONTENT_SCHEMA_VERSION}.`
    );
  }
  if (identity.mode === 'edit') {
    if (source.requirementId && identity.id && source.requirementId !== identity.id) {
      diagnostics.push(
        `Exported from another requirement (${source.code || source.requirementId}).`
      );
    }
    if (source.version && identity.version && source.version !== identity.version) {
      diagnostics.push(
        `Exported from version ${source.version}; this requirement is at version ${identity.version}.`
      );
    }
    const currentCode = identity.code ?? current.code;
    if (source.code && source.code !== currentCode) {
      diagnostics.push(
        `Code ${source.code} was not applied; the code of a saved requirement does not change.`
      );
    }
  } else if (source.requirementId) {
    diagnostics.push(
      `Exported from the saved requirement ${source.code || source.requirementId}; check the code before creating a new requirement.`
    );
  }

  return {
    values: {
      code: identity.mode === 'edit' ? current.code : source.code,
      title: fields.title,
      description: fields.description,
      priority: fields.priority,
      parentId: fields.parentId,
      ownerUserId: fields.ownerUserId,
      conversationId: fields.conversationId,
    },
    diagnostics,
  };
}

/** Download name for an exported requirement: `{code}.requirement.yaml`. */
export function requirementYamlFileName(code: string): string {
  return contentFileName(code, 'requirement', 'yaml');
}
