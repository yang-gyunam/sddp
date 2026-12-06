/**
 * Spec Form ↔ content model mapping for YAML import/export.
 *
 * Filling the form keeps every string exactly as decoded. Saving still goes through
 * buildSpecSubmit, the existing form save rules, so a filled form saves the same request
 * as a form typed by hand.
 */
import {
  SPEC_CONTENT_SCHEMA_VERSION,
  type CreateSpecRequest,
  type SpecAcceptanceCondition,
  type SpecContentModel,
  type SpecContentDecodeResult,
  type SpecContentSource,
  type SpecStatus,
  type UpdateSpecRequest,
} from '../types';

/** Raw form state, before the save rules apply. */
export interface SpecFormValues {
  code: string;
  title: string;
  description: string;
  decision: string;
  context: string;
  scope: string;
  outOfScope: string;
  definitions: string;
  acceptanceCriteria: string;
  acceptanceConditions: SpecAcceptanceCondition[];
  ownerIds: string[];
  reviewTrigger: string;
  requirementId: string;
  bornFromConversationId: string;
}

/** The spec the form belongs to. Only edit forms have server-owned identity. */
export interface SpecFormIdentity {
  mode: 'create' | 'edit';
  id?: string;
  code?: string;
  version?: string;
  status?: SpecStatus;
}

export function cloneConditions(conditions: SpecAcceptanceCondition[]): SpecAcceptanceCondition[] {
  return conditions.map((condition) => ({
    ...condition,
    test: condition.test ? { ...condition.test } : undefined,
  }));
}

/** Whether this form sends acceptance conditions when it saves. */
export function savesAcceptanceConditions(identity: SpecFormIdentity): boolean {
  return identity.mode === 'create' || !!identity.version;
}

/** Whether filling the form would replace something the user already has in it. */
export function hasSpecFormContent(values: SpecFormValues, identity: SpecFormIdentity): boolean {
  const strings = [
    values.title,
    values.description,
    values.decision,
    values.context,
    values.scope,
    values.outOfScope,
    values.definitions,
    values.acceptanceCriteria,
    values.reviewTrigger,
    values.requirementId,
    values.bornFromConversationId,
  ];
  if (identity.mode === 'create') strings.push(values.code);
  return (
    strings.some((value) => value.length > 0) ||
    values.ownerIds.length > 0 ||
    values.acceptanceConditions.length > 0
  );
}

/** Current form state as content for the encoder. */
export function specFormToContent(
  values: SpecFormValues,
  identity: SpecFormIdentity
): SpecContentModel {
  const source: SpecContentSource = {
    code: identity.mode === 'edit' ? (identity.code ?? values.code) : values.code,
  };
  if (identity.mode === 'edit') {
    if (identity.id) source.specId = identity.id;
    if (identity.version) source.version = identity.version;
    if (identity.status) source.status = identity.status;
  }
  return {
    schemaVersion: SPEC_CONTENT_SCHEMA_VERSION,
    kind: 'sddp.spec',
    source,
    fields: {
      title: values.title,
      description: values.description,
      decision: values.decision,
      context: values.context,
      scope: values.scope,
      outOfScope: values.outOfScope,
      definitions: values.definitions,
      acceptanceCriteria: values.acceptanceCriteria,
      acceptanceConditions: cloneConditions(values.acceptanceConditions),
      owners: [...values.ownerIds],
      reviewTrigger: values.reviewTrigger,
      requirementId: values.requirementId,
      bornFromConversationId: values.bornFromConversationId,
    },
  };
}

export interface SpecFormFill {
  values: SpecFormValues;
  diagnostics: string[];
}

/** Form state from decoded content, with the diagnostics of §4.4.1. Nothing is saved. */
export function specContentToForm(
  decoded: SpecContentDecodeResult,
  identity: SpecFormIdentity,
  current: SpecFormValues
): SpecFormFill {
  const { content, inputSchemaVersion } = decoded;
  const { source, fields } = content;
  const diagnostics: string[] = [...(decoded.diagnostics ?? [])];

  if (inputSchemaVersion < SPEC_CONTENT_SCHEMA_VERSION) {
    diagnostics.push(
      `Promoted from schemaVersion ${inputSchemaVersion} to ${SPEC_CONTENT_SCHEMA_VERSION}.`
    );
  }
  if (identity.mode === 'edit') {
    if (source.specId && identity.id && source.specId !== identity.id) {
      diagnostics.push(`Exported from another spec (${source.code || source.specId}).`);
    }
    if (source.version && identity.version && source.version !== identity.version) {
      diagnostics.push(
        `Exported from version ${source.version}; this spec is at version ${identity.version}.`
      );
    }
    const currentCode = identity.code ?? current.code;
    if (source.code && source.code !== currentCode) {
      diagnostics.push(
        `Code ${source.code} was not applied; the code of a saved spec does not change.`
      );
    }
  } else if (source.specId) {
    diagnostics.push(
      `Exported from the saved spec ${source.code || source.specId}; check the code before creating a new spec.`
    );
  }
  if (fields.acceptanceConditions.length > 0 && !savesAcceptanceConditions(identity)) {
    diagnostics.push(
      `${fields.acceptanceConditions.length} acceptance condition(s) in the file are not saved from this form.`
    );
  }

  return {
    values: {
      code: identity.mode === 'edit' ? current.code : source.code,
      title: fields.title,
      description: fields.description,
      decision: fields.decision,
      context: fields.context,
      scope: fields.scope,
      outOfScope: fields.outOfScope,
      definitions: fields.definitions,
      acceptanceCriteria: fields.acceptanceCriteria,
      acceptanceConditions: cloneConditions(fields.acceptanceConditions),
      ownerIds: [...fields.owners],
      reviewTrigger: fields.reviewTrigger,
      requirementId: fields.requirementId,
      bornFromConversationId: fields.bornFromConversationId,
    },
    diagnostics,
  };
}

/** The existing form save rules: strings are trimmed; criteria stay exact when conditions point into them. */
export function buildSpecSubmit(
  values: SpecFormValues,
  identity: SpecFormIdentity
): CreateSpecRequest | UpdateSpecRequest {
  const markdown = values.acceptanceConditions.length
    ? values.acceptanceCriteria
    : values.acceptanceCriteria.trim();
  const owners = values.ownerIds.join(', ').trim();

  if (identity.mode === 'create') {
    const data: CreateSpecRequest = {
      code: values.code.trim(),
      title: values.title.trim(),
      description: values.description.trim(),
      decision: values.decision.trim(),
      context: values.context.trim(),
      scope: values.scope.trim(),
      outOfScope: values.outOfScope.trim(),
      definitions: values.definitions.trim(),
      acceptanceCriteria: markdown,
      acceptanceConditions: values.acceptanceConditions,
      owners,
      reviewTrigger: values.reviewTrigger.trim(),
    };
    if (values.requirementId.trim()) data.requirementId = values.requirementId.trim();
    if (values.bornFromConversationId.trim()) {
      data.bornFromConversationId = values.bornFromConversationId.trim();
    }
    return data;
  }

  return {
    title: values.title.trim(),
    description: values.description.trim(),
    decision: values.decision.trim(),
    context: values.context.trim(),
    scope: values.scope.trim(),
    outOfScope: values.outOfScope.trim(),
    definitions: values.definitions.trim(),
    acceptanceCriteria: markdown,
    acceptanceConditions: identity.version ? values.acceptanceConditions : undefined,
    expectedVersion: identity.version,
    owners,
    reviewTrigger: values.reviewTrigger.trim(),
    requirementId: values.requirementId.trim() || undefined,
    bornFromConversationId: values.bornFromConversationId.trim() || undefined,
  } satisfies UpdateSpecRequest;
}

/** Download name for an exported spec: `{code}.spec.yaml`, limited to safe file name characters. */
export function specYamlFileName(code: string): string {
  const safe = code
    .trim()
    .replace(/[^A-Za-z0-9._-]+/g, '_')
    .replace(/^[._]+/, '');
  return `${safe || 'spec'}.spec.yaml`;
}
