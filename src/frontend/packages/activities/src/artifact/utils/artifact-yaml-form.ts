import type { ContentDecodeResult } from '../../shared/content/content-import';
import type {
  UpdateArtifactMetadataRequest,
  UpsertArtifactRequest,
} from '../services/ArtifactService';
import type { Artifact } from '../types';
import type { ArtifactContent, ArtifactContentFields } from '../types/artifact-content';

export function artifactPathForWrite(path: string, current?: string): string {
  return path === current ? path : path.trim();
}

export function artifactFormValues(artifact?: Artifact | null): ArtifactContentFields {
  return {
    artifactPath: artifact?.artifactPath ?? '',
    artifactType: artifact?.artifactType ?? 'Entity',
    entityName: artifact?.entityName ?? '',
    specId: artifact?.specId ?? '',
    glossaryTermId: artifact?.glossaryTermId ?? '',
    sourceConversationId: artifact?.sourceConversationId ?? '',
    sourceRequirementId: artifact?.sourceRequirementId ?? '',
    ownerUserId: artifact?.ownerUserId ?? '',
  };
}

export function artifactContent(
  fields: ArtifactContentFields,
  saved?: Artifact | null
): ArtifactContent {
  return {
    schemaVersion: 1,
    kind: 'sddp.artifact',
    source: saved ? { artifactId: saved.id, updatedAt: saved.updatedAt } : {},
    fields: { ...fields },
  };
}

export function artifactContentDiagnostics(
  decoded: ContentDecodeResult<ArtifactContent>,
  saved?: Artifact | null
): string[] {
  const diagnostics = [...(decoded.diagnostics ?? [])];
  const { artifactId, updatedAt } = decoded.content.source;
  if (artifactId && artifactId !== saved?.id) {
    diagnostics.push(`This file was exported from artifact ${artifactId}.`);
  } else if (saved && updatedAt && updatedAt !== saved.updatedAt) {
    diagnostics.push(
      `This file was exported at ${updatedAt}. The artifact was updated at ${saved.updatedAt}.`
    );
  }
  return diagnostics;
}

export function artifactCreateRequest(fields: ArtifactContentFields): UpsertArtifactRequest {
  return {
    ...fields,
    contentHash: 'pending',
    generatorVersion: '1.0.0',
    templateVersion: '1.0.0',
    glossaryTermId: fields.glossaryTermId || undefined,
    sourceConversationId: fields.sourceConversationId || undefined,
    sourceRequirementId: fields.sourceRequirementId || undefined,
    ownerUserId: fields.ownerUserId || undefined,
  };
}

export function artifactMetadataRequest(
  fields: ArtifactContentFields,
  expectedUpdatedAt: string
): UpdateArtifactMetadataRequest {
  if (!fields.specId || !fields.artifactPath.trim())
    throw new Error('A specification and an artifact path are required.');
  return {
    ...fields,
    expectedUpdatedAt,
    glossaryTermId: fields.glossaryTermId || null,
    sourceConversationId: fields.sourceConversationId || null,
    sourceRequirementId: fields.sourceRequirementId || null,
    ownerUserId: fields.ownerUserId || null,
  };
}
