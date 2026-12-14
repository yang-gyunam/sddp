import type { Component, Snippet } from 'svelte';
import type {
  ConversationAiReload,
  ConversationAiRun,
  ConversationAiScope,
} from '../ai/stores/conversation-ai-run.svelte';
import type {
  MemberConversationReplies,
  MemberReplyReload,
  MemberReplyScope,
} from '../ai/stores/member-conversation-replies.svelte';
import type { AiAnalysisClient } from '../ai/services/AiAnalysisService';
import type { ConversationEvidenceContext } from '../ai/types/evidence.types';
import type { ProjectSearchHit } from '../projects/services/ProjectSearchService';
import type {
  ParticipantScope,
  ProjectParticipantExtension,
} from '../projects/stores/project-participant-extension.svelte';

/**
 * Edition extension slots.
 *
 * Shared code asks for a slot and keeps its own behaviour when nothing fills it, which is how the
 * Free edition runs. The Pro edition fills the slots once, before the app mounts, from
 * packages/web/src/edition. After `sealEdition()` the slots no longer change, so readers need no
 * reactivity.
 */

/** The entities an AI chat can be about. */
export type DetailChatEntityType =
  | 'Spec'
  | 'Requirement'
  | 'GlossaryTerm'
  | 'Artifact'
  | 'Task'
  | 'Diagram'
  | 'Conversation'
  | 'Topic'
  | 'KnowledgePage'
  | 'ProjectFile';

export type DetailChatTarget = { projectId: string } & (
  | {
      entityType: Exclude<DetailChatEntityType, 'ProjectFile'>;
      entityId: string;
      canProposeSpec?: boolean;
    }
  | { entityType: 'ProjectFile'; filePath: string; fileRevision?: string; fileCommit?: string }
);

/** What shared pages use of an entity's AI chat. */
export interface DetailChatHandle {
  readonly visible: boolean;
  readonly open: boolean;
  toggle(event: MouseEvent): void;
  close(): void;
}

export type ConversationCandidateModalProps = {
  scope: {
    tenantId: string;
    projectId: string;
    conversationId: string;
    memberId: string;
    userId: string;
    requesterId: string;
  };
  displayName: string;
  canRead: boolean;
  canManage: boolean;
  isCurrent: () => boolean;
  onClose: () => void;
};

export type SpecChangeReviewProps = {
  tenantId: string;
  projectId: string;
  specId: string;
  previousId: string | null;
};

export type MemberCodeProposalComposerProps = {
  tenantId: string;
  projectId: string;
  conversationId: string;
  enabled?: boolean;
  disabled: boolean;
  onSubmit: (content: string) => Promise<boolean>;
};

type EditionTabRoute = (
  canonicalPath: string,
  canAccess: (projectId: string) => boolean,
  openAccessDeniedTab: (
    title: string,
    icon: string,
    path: string,
    menu: string,
    message: string
  ) => void
) => boolean;

export type ProjectToolsExtensionProps = {
  projectId: string;
  members?: { userId: string; displayName: string; role: string }[];
};

/** What shared pages show of an AI member. */
export type EditionAiMember = { id: string; displayName: string };

export type AiMembersPanelProps = {
  tenantId: string;
  projectId: string;
  canManage?: boolean;
  tabId?: string;
  userId?: string;
  selected?: string;
  onSelect?: () => void;
  onClose?: () => void;
  /** Members, a row snippet, create/detail/status snippets and a refresh function. */
  children: Snippet<
    [EditionAiMember[], Snippet<[EditionAiMember]>, Snippet, Snippet, Snippet, () => Promise<void>]
  >;
};

/** A component the edition loads on first use, so it stays out of the startup bundle. */
export type LazyEditionComponent<Props extends object> = () => Promise<{
  default: Component<Props & Record<string, unknown>>;
}>;

/** A page the edition adds under Settings > System. It opens in its own tab, like its neighbours. */
export interface SystemSettingsPage {
  /** Last part of `/settings/system/{id}` and of the menu id. */
  id: string;
  title: string;
  icon: string;
  load: LazyEditionComponent<{ tabId?: string }>;
}

export interface EditionSlots {
  /** Creates the AI chat of the entity `target` describes. */
  createDetailChat: (target: () => DetailChatTarget | undefined) => DetailChatHandle;
  DetailChatPanel: LazyEditionComponent<{ chat: DetailChatHandle }>;
  SavedDetailChatPage: LazyEditionComponent<{ projectId: string; chatKey: string }>;
  createConversationAiRun: (
    scope: ConversationAiScope,
    reload: ConversationAiReload
  ) => ConversationAiRun;
  ConversationAiRunPanel: LazyEditionComponent<{ run: ConversationAiRun }>;
  createMemberConversationReplies: (
    scope: MemberReplyScope,
    reload: MemberReplyReload
  ) => MemberConversationReplies;
  MemberCodeProposalComposer: LazyEditionComponent<MemberCodeProposalComposerProps>;
  openMemberCodeProposalTab: EditionTabRoute;
  ConversationEvidenceSection: LazyEditionComponent<ConversationEvidenceContext>;
  ConversationCandidateModal: LazyEditionComponent<ConversationCandidateModalProps>;
  createProjectParticipantExtension: (scope: () => ParticipantScope) => ProjectParticipantExtension;
  SpecChangeReview: LazyEditionComponent<SpecChangeReviewProps>;
  ProjectToolsExtension: LazyEditionComponent<ProjectToolsExtensionProps>;
  createAiAnalysisService: (tenantId: string, projectId: string) => AiAnalysisClient;
  resetAiAnalysisService: () => void;
  /** Opens a search hit of a kind only the edition knows; false leaves it to the shared handler. */
  openProjectSearchHit: (projectId: string, hit: ProjectSearchHit) => boolean;
  AiMembersPanel: LazyEditionComponent<AiMembersPanelProps>;
  /** The Generation tab note naming the edition's generation tool. */
  GenerationToolNotice: LazyEditionComponent<Record<string, never>>;
  /** Listed after the shared pages of Settings > System. */
  systemSettingsPages: readonly SystemSettingsPage[];
  /** Opens a saved AI chat link (`canonicalPath`) in a tab; false when the path is not one. */
  openSavedChatTab: EditionTabRoute;
}

const slots: Partial<EditionSlots> = {};
let sealed = false;

export function provideEdition<K extends keyof EditionSlots>(
  name: K,
  value: EditionSlots[K]
): void {
  if (sealed)
    throw new Error(`Edition slot "${name}" was registered after the edition was sealed.`);
  slots[name] = value;
}

export function editionSlot<K extends keyof EditionSlots>(name: K): EditionSlots[K] | undefined {
  return slots[name];
}

/** Ends registration. The app calls it right before mounting (packages/web/src/edition). */
export function sealEdition(): void {
  sealed = true;
}
