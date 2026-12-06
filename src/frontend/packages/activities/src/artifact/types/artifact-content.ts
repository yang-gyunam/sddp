import type { ArtifactType } from './artifact.types';

export interface ArtifactContentFields {
  artifactPath: string;
  artifactType: ArtifactType;
  entityName: string;
  specId: string;
  glossaryTermId: string;
  sourceConversationId: string;
  sourceRequirementId: string;
  ownerUserId: string;
}

export interface ArtifactContent {
  schemaVersion: 1;
  kind: 'sddp.artifact';
  source: { artifactId?: string | null; updatedAt?: string | null };
  fields: ArtifactContentFields;
}
