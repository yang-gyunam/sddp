import { importRows } from '../../shared/content/content-import';
import type { ImportAdapter } from '../../shared/content/import-types';
import { getProjectCapabilities } from '../../shared/state/projectCapabilities';
import {
  decodeArtifactContent,
  encodeArtifactContent,
  getArtifactById,
  updateArtifactMetadata,
} from '../services/ArtifactService';
import type { Artifact } from '../types';
import type { ArtifactContent } from '../types/artifact-content';
import {
  artifactContent,
  artifactContentDiagnostics,
  artifactFormValues,
  artifactMetadataRequest,
  artifactPathForWrite,
} from './artifact-yaml-form';

export const ARTIFACT_UPDATED_EVENT = 'sddp:artifact-updated';

interface ArtifactImportTarget {
  artifact: Artifact;
  editable: boolean;
}

export const artifactImportAdapter: ImportAdapter<ArtifactImportTarget, ArtifactContent> = {
  noun: 'artifact',
  fileKind: 'artifact',
  notEditable: 'You need generation permission to update artifacts in this project.',
  async load(ctx, id) {
    const [artifact, access] = await Promise.all([
      getArtifactById(ctx.tenantId, ctx.projectId, id),
      getProjectCapabilities(ctx.projectId, ctx.tenantId),
    ]);
    if (
      artifact.tenantId !== ctx.tenantId ||
      artifact.projectId !== ctx.projectId ||
      access.tenantId !== ctx.tenantId ||
      access.projectId !== ctx.projectId ||
      !access.permissions.includes('project:read')
    ) {
      throw new Error('This artifact is unavailable in this project.');
    }
    return {
      artifact,
      editable: access.canWrite && access.permissions.includes('generation:execute'),
    };
  },
  target: ({ artifact, editable }) => ({
    id: artifact.id,
    code: artifact.artifactPath,
    version: '',
    updatedAt: artifact.updatedAt,
    editable,
  }),
  decode: (ctx, format, body) => decodeArtifactContent(ctx.tenantId, ctx.projectId, format, body),
  encode: async (ctx, format, { artifact }) =>
    (
      await encodeArtifactContent(
        ctx.tenantId,
        ctx.projectId,
        format,
        artifactContent(artifactFormValues(artifact), artifact)
      )
    ).text,
  rows: ({ artifact }, content) => {
    const before = artifactFormValues(artifact);
    const after = content.fields;
    return importRows([
      [
        'artifactPath',
        'Artifact Path',
        before.artifactPath,
        artifactPathForWrite(after.artifactPath, before.artifactPath),
      ],
      ['artifactType', 'Artifact Type', before.artifactType, after.artifactType],
      ['entityName', 'Entity Name', before.entityName, after.entityName],
      ['specId', 'Specification', before.specId, after.specId.toLowerCase()],
      [
        'glossaryTermId',
        'Glossary Term',
        before.glossaryTermId,
        after.glossaryTermId.toLowerCase(),
      ],
      [
        'sourceConversationId',
        'Source Conversation',
        before.sourceConversationId,
        after.sourceConversationId.toLowerCase(),
      ],
      [
        'sourceRequirementId',
        'Source Requirement',
        before.sourceRequirementId,
        after.sourceRequirementId.toLowerCase(),
      ],
      ['ownerUserId', 'Owner', before.ownerUserId, after.ownerUserId.toLowerCase()],
    ]);
  },
  diagnostics: (decoded, { artifact }) => artifactContentDiagnostics(decoded, artifact),
  async apply(ctx, { artifact, editable }, content, _version, expectedUpdatedAt) {
    if (!expectedUpdatedAt) throw new Error('Reload the artifact before applying the import.');
    const fields = {
      ...content.fields,
      artifactPath: artifactPathForWrite(content.fields.artifactPath, artifact.artifactPath),
    };
    const saved = await updateArtifactMetadata(
      ctx.tenantId,
      ctx.projectId,
      artifact.id,
      artifactMetadataRequest(fields, expectedUpdatedAt)
    );
    window.dispatchEvent(new CustomEvent<Artifact>(ARTIFACT_UPDATED_EVENT, { detail: saved }));
    return { item: { artifact: saved, editable } };
  },
};
