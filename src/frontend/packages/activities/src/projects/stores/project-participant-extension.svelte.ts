import { editionSlot } from '../../edition/registry';

export interface ExtensionMember {
  id: string;
  displayName: string;
  role: string;
  participationId?: string;
  isActive: boolean;
  history?: {
    status: 'unprepared' | 'queued' | 'running' | 'ready' | 'failed';
    sourceCount: number;
    processedCount: number;
    errorCode: string | null;
  };
}

export interface ParticipantScope {
  tenantId: string;
  projectId: string;
  conversationId: string;
  userId: string;
}

/** The shared behaviour: no participants beyond the project's people. */
export function createSharedParticipantExtension(_scope: () => ParticipantScope) {
  return {
    get participants(): ExtensionMember[] {
      return [];
    },
    get canReadCandidates() {
      return false;
    },
    get canManageCandidates() {
      return false;
    },
    get canManage() {
      return false;
    },
    get loading() {
      return false;
    },
    get error() {
      return '';
    },
    candidates(_query: string): ExtensionMember[] {
      return [];
    },
    async refresh(): Promise<void> {},
    async retryPreparation(_memberId: string): Promise<void> {},
    async add(_memberId: string): Promise<boolean> {
      return false;
    },
    async remove(_memberId: string): Promise<boolean> {
      return false;
    },
  };
}

export type ProjectParticipantExtension = ReturnType<typeof createSharedParticipantExtension>;

export function createProjectParticipantExtension(
  scope: () => ParticipantScope
): ProjectParticipantExtension {
  return (
    editionSlot('createProjectParticipantExtension')?.(scope) ??
    createSharedParticipantExtension(scope)
  );
}
