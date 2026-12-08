<!-- Section: ChannelView — Conversations > Channel/DM/Global, Projects > Conversations -->
<script lang="ts">
  import type { Snippet } from 'svelte';
  import ConversationEvidenceSection from '../../../ai/components/sections/ConversationEvidenceSection.svelte';
  import type { ConversationEvidenceContext } from '../../../ai/types/evidence.types';
  import { navigateToEntity } from '../../../shared/navigation/entityNavigation';
  import { onDestroy, untrack } from 'svelte';
  import { keepMessageBottomVisible } from '../../actions/keepMessageBottomVisible';
  import { Icon, Button, IconButton, Spinner, ResizeHandle } from '@sddp/ui';
  import { PageBody, PageShell, RouterService, SidebarDetailLayout, toast } from '@sddp/shell';
  import { tabActions } from '@sddp/shell/stores';
  import { getConversationHubService } from '../../services';
  import MessageBubble from '../idioms/MessageBubble.svelte';
  import ConversationAiRunPanel from '../../../ai/components/idioms/ConversationAiRunPanel.svelte';
  import { createConversationAiRun } from '../../../ai/stores/conversation-ai-run.svelte';
  import MessageInput from '../idioms/MessageInput.svelte';
  import { createMemberConversationReplies } from '../../../ai/stores/member-conversation-replies.svelte';
  import EditionSlot from '../../../edition/EditionSlot.svelte';
  import { editionSlot } from '../../../edition/registry';
  import { createProjectParticipantExtension } from '../../../projects/stores/project-participant-extension.svelte';
  import { ConversationHeader } from '../idioms';
  import ParticipantsPanel from './ParticipantsPanel.svelte';
  import { captureAuthenticatedSession, getAuthState } from '@sddp/shell/auth';
  import { createConversationService } from '../../services';
  import type {
    Message,
    CreateMessageRequest,
    ChannelDetail,
    ConversationMember,
    LinkedRequirement,
  } from '../../types';
  import type { ChannelEntryStatus } from '../../types';
  import RequirementForm from '../../../requirements/components/idioms/RequirementForm.svelte';
  import type { CreateRequirementRequest, RequirementLevel } from '../../../requirements/types';
  import { createRequirementService } from '../../../requirements/services';
  import {
    getConversationViewMode,
    subscribeConversationView,
    removeConversation,
    removeDirectMessage,
    setSelectedConversation,
    type ConversationViewMode,
  } from '../../stores';
  import { loadGlobalConversationsSidebar } from '../../actions';
  import type { ConversationMessageDto } from '../../services';

  interface Props {
    conversationId: string;
    conversationName: string;
    conversationDescription?: string;
    headerIcon?: string;
    /**
     * DTO. domain ConversationType(Channel/Forum/DM).
     * - 'channel': channel DTO(MessagesPage)
     * - 'conversation': DTO(ConversationMessagesPage)
     * API (/conversations/{id}/messages).
     */
    sourceType?: 'channel' | 'conversation';
    /** Conversation type hint for enabling status controls on DMs */
    conversationType?: 'Channel' | 'Forum' | 'DirectMessage';
    tenantId?: string;
    projectId?: string;
    allowRequirementExtract?: boolean;
    tabId?: string;
    groupId?: string;
    channelStatus?: ChannelEntryStatus | null;
    readonly?: boolean;
    referenceMessage?: string;
    referenceTime?: string;
    hideParticipantPanel?: boolean;
    /** Hide internal header (for Pattern B layout where header is rendered externally) */
    showHeader?: boolean;
    onClose?: () => void;
    onStatusChange?: (status: ChannelEntryStatus) => void;
    onMembersChanged?: (conversationId: string, members: ConversationMember[]) => void;
    onSendInvitation?: (userId: string, displayName: string) => Promise<void>;
    detailActions?: Snippet;
    bodyRightPanel?: Snippet;
    bodyRightWidth?: number;
    onBodyRightWidthChange?: (width: number) => void;
    auxiliaryPanel?: Snippet;
    auxiliaryOpen?: boolean;
    class?: string;
  }

  let {
    conversationId,
    conversationName,
    conversationDescription,
    headerIcon = 'hash',
    sourceType = 'channel',
    conversationType,
    tenantId,
    projectId,
    allowRequirementExtract = false,
    tabId,
    groupId = '',
    channelStatus: propChannelStatus = null,
    readonly: isReadOnlyProp = false,
    referenceMessage,
    referenceTime,
    hideParticipantPanel = false,
    showHeader: showHeaderProp = true,
    onClose,
    onStatusChange,
    onMembersChanged,
    onSendInvitation,
    detailActions,
    bodyRightPanel,
    bodyRightWidth,
    onBodyRightWidthChange,
    auxiliaryPanel,
    auxiliaryOpen = false,
    class: className = '',
  }: Props = $props();

  const draftKey = $derived(tabId ? `${tabId}:${conversationId}` : conversationId);

  let service = $derived(
    createConversationService(tenantId ?? getAuthState().user?.tenantId ?? '', projectId ?? '')
  );
  const hubService = getConversationHubService();
  let messages = $state<Message[]>([]);
  let loading = $state(false);
  let sending = $state(false);
  let destroyed = false;
  onDestroy(() => (destroyed = true));
  let error = $state<string | null>(null);
  let nextCursor = $state<string | null>(null);
  let hasMore = $state(false);
  let currentUserId = $state<string | null>(null);
  const memberExtension = createProjectParticipantExtension(() => ({
    tenantId: tenantId ?? getAuthState().user?.tenantId ?? '',
    projectId: projectId ?? '',
    conversationId: !hideParticipantPanel && conversationType === 'Channel' ? conversationId : '',
    userId: currentUserId ?? '',
  }));
  let messagesContainer: HTMLDivElement;
  let viewMode = $state<ConversationViewMode>(getConversationViewMode('chat'));
  let hubConnected = $state(false);
  let hubError = $state<string | null>(null);
  let extractingMessage = $state<Message | null>(null);
  let extractInitialData = $state<{
    code?: string;
    title?: string;
    description?: string;
    level?: RequirementLevel;
  } | null>(null);
  let extractLoading = $state(false);
  let extractError = $state<string | null>(null);

  // Right panel (Participants) resize state
  let participantsPanelWidth = $state(224); // default w-56 = 224px
  const minParticipantsWidth = 180;
  const maxParticipantsWidth = 400;
  let isParticipantsResizing = $state(false);
  let participantsRafId: number | null = null;
  let cleanupResize: (() => void) | null = null;

  function handleParticipantsResizeStart(e: PointerEvent) {
    e.preventDefault();
    isParticipantsResizing = true;
    const startX = e.clientX;
    const startWidth = participantsPanelWidth;

    function onPointerMove(moveEvent: PointerEvent) {
      if (participantsRafId !== null) {
        cancelAnimationFrame(participantsRafId);
      }
      participantsRafId = requestAnimationFrame(() => {
        // Reverse direction: drag left = increase width
        const delta = startX - moveEvent.clientX;
        participantsPanelWidth = Math.min(
          maxParticipantsWidth,
          Math.max(minParticipantsWidth, startWidth + delta)
        );
        participantsRafId = null;
      });
    }

    function onPointerUp() {
      if (participantsRafId !== null) {
        cancelAnimationFrame(participantsRafId);
        participantsRafId = null;
      }
      isParticipantsResizing = false;
      document.removeEventListener('pointermove', onPointerMove);
      document.removeEventListener('pointerup', onPointerUp);
      cleanupResize = null;
    }

    document.addEventListener('pointermove', onPointerMove);
    document.addEventListener('pointerup', onPointerUp);

    // Store cleanup function for unmount during active resize
    cleanupResize = () => {
      if (participantsRafId !== null) {
        cancelAnimationFrame(participantsRafId);
        participantsRafId = null;
      }
      isParticipantsResizing = false;
      document.removeEventListener('pointermove', onPointerMove);
      document.removeEventListener('pointerup', onPointerUp);
    };
  }

  // Clean up resize listeners if component unmounts during active resize
  $effect(() => {
    return () => {
      cleanupResize?.();
      cleanupResize = null;
    };
  });

  let channelDetail = $state<ChannelDetail | null>(null);
  let linkedRequirements = $state<LinkedRequirement[]>([]);
  let channelStatus = $state<ChannelEntryStatus | null>(null);
  // Resolved name/description from API (overrides prop when loaded)
  let resolvedName = $state<string | null>(null);
  let resolvedDescription = $state<string | null>(null);
  const displayName = $derived(resolvedName || conversationName);
  const displayDescription = $derived(resolvedDescription || conversationDescription);
  const creatorName = $derived.by(() => {
    const participants = channelDetail?.participants ?? [];
    if (participants.length === 0) return null;

    const owner = participants.find((member) => (member.role ?? '').toLowerCase() === 'owner');
    if (owner?.user?.name) return owner.user.name;

    const earliest = [...participants].sort(
      (a, b) => new Date(a.joinedAt).getTime() - new Date(b.joinedAt).getTime()
    )[0];
    return earliest?.user?.name ?? null;
  });
  let statusLoading = $state(false);
  let suppressClosedToastUntil = $state(0);

  // Sync status from props when explicitly provided.
  // Do not reset to null on missing prop; API hydration can set the latest status afterward.
  $effect(() => {
    if (propChannelStatus != null) {
      channelStatus = propChannelStatus;
      return;
    }

    if (
      (conversationType === 'DirectMessage' || conversationType === 'Channel') &&
      channelStatus == null
    ) {
      channelStatus = 'Active';
    }
  });
  let currentUserRole = $state<string>('Member');

  // Deduplicate messages by ID (real-time hub can deliver duplicates)
  const uniqueMessages = $derived(
    messages
      .filter((msg, idx, arr) => arr.findIndex((m) => m.id === msg.id) === idx)
      .map((message) => memberReplies.decorate(message))
  );

  /** Whether status controls should be shown (Channels via sourceType or conversationType, DMs via conversationType) */
  const hasStatusControls = $derived(
    sourceType === 'conversation' ||
      conversationType === 'Channel' ||
      conversationType === 'DirectMessage'
  );
  const isDirectMessage = $derived(conversationType === 'DirectMessage');
  const isChannelReadOnly = $derived(
    isReadOnlyProp || (hasStatusControls && channelStatus != null && channelStatus !== 'Active')
  );
  const aiRun = createConversationAiRun(
    () => ({
      tenantId: tenantId ?? getAuthState().user?.tenantId ?? '',
      projectId: projectId ?? '',
      containerType: 'conversation',
      containerId: conversationId,
      readonly: isChannelReadOnly,
    }),
    async (isCurrent, passiveOutputId) => {
      await loadMessages(true, isCurrent, true, passiveOutputId);
      return messages;
    }
  );

  const memberReplyConversationId = $derived(
    conversationType === 'Channel' || (conversationType === undefined && sourceType === 'channel')
      ? conversationId
      : ''
  );
  const memberCodeProposalComposer = editionSlot('MemberCodeProposalComposer');
  const memberReplies = createMemberConversationReplies(
    () => ({
      tenantId: tenantId ?? getAuthState().user?.tenantId ?? '',
      projectId: projectId ?? '',
      conversationId: memberReplyConversationId,
      readonly: isChannelReadOnly,
    }),
    async (isCurrent, outputIds) => {
      await loadMessages(true, isCurrent, true, outputIds);
      return messages;
    }
  );

  const canConclude = $derived(
    !isReadOnlyProp &&
      hasStatusControls &&
      channelStatus === 'Active' &&
      (isDirectMessage || currentUserRole.toLowerCase() === 'owner')
  );
  const canCloseFromHeader = $derived(!!onClose || !!tabId);

  function handleHeaderClose(): void {
    if (onClose) {
      onClose();
      return;
    }

    if (tabId) {
      tabActions.closeTab(tabId, groupId || undefined);
    }
  }

  async function handleConclude(): Promise<void> {
    if (!canConclude) return;
    statusLoading = true;
    try {
      await ensureContext();
      const isDM = conversationType === 'DirectMessage';
      const result = isDM
        ? await service.concludeDM(conversationId)
        : await service.concludeChannel(conversationId);
      channelStatus = result.channelStatus ?? 'Concluded';
      onStatusChange?.('Concluded');
      toast.success(isDM ? 'Conversation concluded' : 'Channel concluded');
      suppressClosedToastUntil = Date.now() + 5000;

      if (isDM) {
        if (typeof window !== 'undefined') {
          window.dispatchEvent(
            new CustomEvent('sddp:dm-concluded', {
              detail: { conversationId },
            })
          );
        }
        // 1. Sidebar store DM +
        removeDirectMessage(conversationId);
        setSelectedConversation(null);
        // 2.
        if (tabId) {
          tabActions.closeTab(tabId, groupId || undefined);
        }
        // 3. onClose (GlobalConversationsPage inline view)
        onClose?.();
        // 4. DM
        const resolvedTenantId = tenantId ?? getAuthState().user?.tenantId ?? '';
        if (resolvedTenantId) {
          loadGlobalConversationsSidebar(resolvedTenantId);
        }
      }
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Failed to conclude');
    } finally {
      statusLoading = false;
    }
  }

  async function handleRemoveMember(member: ConversationMember): Promise<void> {
    const isSelf = member.user.id === currentUserId;
    try {
      await ensureContext();
      await service.removeConversationMember(conversationId, member.user.id);

      if (isSelf) {
        // Self-removal (Leave): close tab + remove from sidebar
        toast.info(isDirectMessage ? 'Left direct message' : `Left #${displayName}`);
        if (isDirectMessage) {
          removeDirectMessage(conversationId);
          // Notify other views (ProjectConversationsPage) to update their local DM list
          if (typeof window !== 'undefined') {
            window.dispatchEvent(
              new CustomEvent('sddp:dm-concluded', {
                detail: { conversationId, origin: 'self-leave' },
              })
            );
          }
        } else {
          removeConversation(conversationId);
        }
        setSelectedConversation(null);
        if (tabId) {
          tabActions.closeTab(tabId, groupId || undefined);
        }
        onClose?.();
      } else {
        toast.success(`${member.user.name} was removed from channel`);
        await loadMembers();
      }
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Failed to remove member');
    }
  }

  async function handleEditMessage(message: Message, newContent: string): Promise<void> {
    try {
      await ensureContext();
      const updated = await service.editConversationMessage(conversationId, message.id, newContent);
      const mapped = mapConversationMessage(updated);
      messages = messages.map((m) => (m.id === mapped.id ? mapped : m));
      toast.success('Message edited');
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Failed to edit message');
    }
  }

  async function handleDeleteMessage(message: Message): Promise<void> {
    try {
      await ensureContext();
      await service.deleteConversationMessage(conversationId, message.id);
      messages = messages.filter((m) => m.id !== message.id);
      toast.success('Message deleted');
    } catch (err) {
      toast.error(err instanceof Error ? err.message : 'Failed to delete message');
    }
  }

  $effect(() => {
    const unsubscribe = subscribeConversationView((state) => {
      viewMode = state.chatMode;
    });
    return unsubscribe;
  });

  function handleSendMessage(message: CreateMessageRequest) {
    void sendMessage(message);
  }

  function submitMemberProposal(content: string) {
    return sendMessage({ type: 'Normal', content });
  }

  function openMemberReplyAction(event: MouseEvent, path: string) {
    if (event.button !== 0 || event.shiftKey || event.ctrlKey || event.metaKey || event.altKey)
      return;
    event.preventDefault();
    if (groupId) tabActions.setActiveGroup(groupId);
    RouterService.navigate(path);
  }

  function mapConversationMessage(message: ConversationMessageDto): Message {
    return {
      id: message.id,
      conversationId: message.conversationId,
      sender: message.sender,
      author: message.author,
      type: message.type,
      content: message.content,
      references: message.references ?? [],
      replyToId: message.replyToId ?? null,
      createdAt: message.createdAt,
      isEdited: message.isEdited,
    };
  }

  function mapChannelMessages(items: Message[]): Message[] {
    return items.map((message) => ({
      ...message,
      references: message.references ?? [],
    }));
  }

  function normalizeMessage(message: Message): Message {
    return {
      ...message,
      references: message.references ?? [],
      replyToId: message.replyToId ?? null,
    };
  }

  const canExtractRequirement = $derived(
    !isReadOnlyProp && allowRequirementExtract && sourceType === 'channel' && !!projectId
  );

  function generateRequirementCode(seed: string): string {
    const cleaned = seed.replace(/[^a-zA-Z0-9]/g, '').toUpperCase();
    const short = cleaned.slice(0, 6) || 'DISC';
    const stamp = new Date().toISOString().slice(2, 10).replace(/-/g, '');
    return `REQ-${short}-${stamp}`;
  }

  function getRequirementTitleFromMessage(message: Message): string {
    const content = message.content?.trim() || '';
    const firstLine = content.split('\n').find((line) => line.trim().length > 0) || '';
    const title = firstLine.trim().slice(0, 80);
    if (title.length > 0) return title;
    return `Requirement from ${displayName}`;
  }

  function handleExtractRequirement(message: Message): void {
    extractingMessage = message;
    extractInitialData = {
      code: generateRequirementCode(conversationId),
      title: getRequirementTitleFromMessage(message),
      description: message.content ?? '',
      level: 'B',
    };
    extractError = null;
  }

  function handleCancelExtract(): void {
    extractingMessage = null;
    extractInitialData = null;
    extractError = null;
  }

  async function handleExtractSubmit(data: CreateRequirementRequest): Promise<void> {
    if (!canExtractRequirement) return;
    extractLoading = true;
    extractError = null;
    try {
      const authState = getAuthState();
      const tenant = authState.user?.tenantId;
      if (!tenant || !projectId) {
        throw new Error('Missing project context');
      }

      const requirementService = createRequirementService(tenant, projectId);
      const detail = await requirementService.createRequirement(data);

      if (sourceType === 'channel') {
        await requirementService.linkConversation(detail.id, {
          conversationId,
        });
      }

      toast.success('Requirement created', { title: detail.title });

      if (typeof window !== 'undefined') {
        window.dispatchEvent(
          new CustomEvent('sddp:navigate', {
            detail: {
              type: 'requirement',
              id: detail.id,
              label: detail.title,
            },
          })
        );
      }

      handleCancelExtract();
    } catch (err) {
      const message = err instanceof Error ? err.message : 'Failed to create requirement';
      extractError = message;
      toast.error(message, { title: 'Requirement Extract' });
    } finally {
      extractLoading = false;
    }
  }

  async function ensureContext(): Promise<void> {
    const authState = getAuthState();
    currentUserId = authState.user?.id ?? null;
    const resolvedTenantId = tenantId ?? authState.user?.tenantId ?? '';
    if (!resolvedTenantId) {
      throw new Error('Missing tenant ID');
    }
  }

  async function loadMessages(
    reset = false,
    isCurrent = () => true,
    propagateError = false,
    passiveOutputId?: string | readonly string[]
  ): Promise<void> {
    const targetConversationId = conversationId;
    const outputIds = typeof passiveOutputId === 'string' ? [passiveOutputId] : passiveOutputId;
    if (!propagateError) {
      loading = true;
      error = null;
    }
    try {
      await ensureContext();
      const cursor = reset ? referenceTime : (nextCursor ?? undefined);
      if (sourceType === 'conversation') {
        const page = await service.getConversationMessages(targetConversationId, {
          cursor,
          limit: 50,
        });
        if (targetConversationId !== conversationId || !isCurrent()) {
          return;
        }
        const batch = page.messages.map(mapConversationMessage).reverse();
        if (passiveOutputId) {
          if (outputIds?.length && !batch.some((message) => outputIds.includes(message.id))) return;
          const existing = new Set(messages.map((message) => message.id));
          messages = [...messages, ...batch.filter((message) => !existing.has(message.id))];
        } else {
          messages = reset ? batch : [...batch, ...messages];
        }
        if (!passiveOutputId) {
          nextCursor = page.nextCursor;
          hasMore = page.hasMore;
        }
      } else {
        const page = await service.getMessages(targetConversationId, {
          cursor,
          limit: 50,
        });
        if (targetConversationId !== conversationId || !isCurrent()) {
          return;
        }
        const batch = mapChannelMessages(page.messages).reverse();
        if (passiveOutputId) {
          if (outputIds?.length && !batch.some((message) => outputIds.includes(message.id))) return;
          const existing = new Set(messages.map((message) => message.id));
          messages = [...messages, ...batch.filter((message) => !existing.has(message.id))];
        } else {
          messages = reset ? batch : [...batch, ...messages];
        }
        if (!passiveOutputId) {
          nextCursor = page.nextCursor;
          hasMore = page.hasMore;
        }
      }
      // Scroll to bottom on initial load (channel selected)
      if (reset && !passiveOutputId) {
        requestAnimationFrame(() => {
          const target =
            referenceMessage &&
            messagesContainer?.querySelector(`[data-message-id="${CSS.escape(referenceMessage)}"]`);
          if (target) target.scrollIntoView({ block: 'center' });
          else messagesContainer?.scrollTo({ top: messagesContainer.scrollHeight });
        });
      }
    } catch (err) {
      if (!isCurrent()) return;
      if (propagateError) throw err;
      error = err instanceof Error ? err.message : 'Failed to load messages';
    } finally {
      if (!propagateError && targetConversationId === conversationId && isCurrent()) {
        loading = false;
      }
    }
  }

  async function sendMessage(message: CreateMessageRequest): Promise<boolean> {
    if (sending || isChannelReadOnly) return false;
    const sessionIsCurrent = captureAuthenticatedSession();
    const sessionTenant = getAuthState().user?.tenantId;
    const targetTenant = tenantId ?? sessionTenant;
    if (!sessionIsCurrent || targetTenant !== sessionTenant) return false;

    const targetConversation = conversationId;
    const targetSource = sourceType;
    const targetProject = projectId;
    const targetService = createConversationService(targetTenant ?? '', targetProject ?? '');
    const isCurrent = () =>
      !destroyed &&
      !isChannelReadOnly &&
      sessionIsCurrent() &&
      conversationId === targetConversation &&
      sourceType === targetSource &&
      projectId === targetProject &&
      (tenantId ?? getAuthState().user?.tenantId) === targetTenant;
    const beforeDispatch = () => {
      if (!isCurrent()) throw new DOMException('Message scope changed', 'AbortError');
    };
    sending = true;
    try {
      await ensureContext();
      if (!isCurrent()) return false;
      const created =
        targetSource === 'conversation'
          ? mapConversationMessage(
              await targetService.postConversationMessage(
                targetConversation,
                message,
                beforeDispatch
              )
            )
          : await targetService.postMessage(targetConversation, message, beforeDispatch);
      if (!isCurrent()) return true;
      if (!messages.some((item) => item.id === created.id)) {
        messages = [...messages, created];
      }
      void memberReplies.sent(created);

      // Always scroll to bottom for own messages
      requestAnimationFrame(() => {
        if (!isCurrent()) return;
        messagesContainer?.scrollTo({
          top: messagesContainer.scrollHeight,
          behavior: 'smooth',
        });
      });
      return true;
    } catch (err) {
      if (isCurrent()) error = err instanceof Error ? err.message : 'Failed to send message';
      return false;
    } finally {
      sending = false;
    }
  }

  function handleLoadMore(): void {
    if (loading || !hasMore) return;
    loadMessages(false);
  }

  async function handleTypingStart(): Promise<void> {
    if (!hubConnected) return;
    try {
      await hubService.startTyping(conversationId);
    } catch (err) {
      console.warn('Failed to send typing start:', err);
    }
  }

  async function handleTypingStop(): Promise<void> {
    if (!hubConnected) return;
    try {
      await hubService.stopTyping(conversationId);
    } catch (err) {
      console.warn('Failed to send typing stop:', err);
    }
  }

  async function loadMembers(): Promise<void> {
    const targetConversationId = conversationId;
    try {
      await ensureContext();

      // Fetch actual conversation detail to get the real name and status
      try {
        const conv = await service.getConversationById(targetConversationId);
        if (conv.name) {
          resolvedName = conv.name;
          resolvedDescription = conv.description ?? null;
          // Update tab title to show real conversation name
          if (tabId) {
            tabActions.updateTab(tabId, { title: conv.name });
          }
        }
        // Always sync channel status from API detail to prevent stale/null status after reload.
        if (conv.channelStatus) {
          channelStatus = conv.channelStatus;
        }
      } catch {
        // Fallback: continue with prop name if API fails
      }

      const members = await service.getConversationMembers(targetConversationId);
      if (targetConversationId !== conversationId) {
        return;
      }
      channelDetail = {
        id: conversationId,
        topic: displayName,
        status: 'Active',
        participantCount: members.length,
        messageCount: messages.length,
        createdAt: new Date().toISOString(),
        concludedAt: null,
        participants: members,
      };
      // Extract current user's role
      if (currentUserId) {
        const myMember = members.find((m) => m.user.id === currentUserId);
        currentUserRole = myMember?.role ?? 'Member';
      }
      // Notify parent of member changes
      onMembersChanged?.(targetConversationId, members);
    } catch {
      if (targetConversationId !== conversationId) {
        return;
      }
      channelDetail = null;
    }
  }

  async function loadLinkedRequirements(): Promise<void> {
    const targetConversationId = conversationId;
    try {
      await ensureContext();
      const requirements = await service.getLinkedRequirements(targetConversationId);
      if (targetConversationId !== conversationId) {
        return;
      }
      linkedRequirements = requirements;
    } catch {
      if (targetConversationId !== conversationId) {
        return;
      }
      linkedRequirements = [];
    }
  }

  function handleLinkedRequirementClick(req: LinkedRequirement): void {
    navigateToEntity(projectId, 'requirement', req.id);
  }

  let prevConversationId = $state<string | null>(null);

  $effect(() => {
    if (!conversationId) {
      prevConversationId = null;
      return;
    }
    if (conversationId === prevConversationId) return;
    prevConversationId = conversationId;
    untrack(() => {
      loadMessages(true);
      loadMembers();
      loadLinkedRequirements();
    });
  });

  $effect(() => {
    if (!conversationId) return;
    const subscriptionConversationId = conversationId;
    let subscribed = true;
    const unsubscribe = hubService.setCallbacks({
      onNewMessage: (message) => {
        if (message.conversationId !== conversationId) return;
        if (messages.some((item) => item.id === message.id)) return;
        messages = [...messages, normalizeMessage(message)];
      },
      onMessageEdited: (message) => {
        if (message.conversationId !== conversationId) return;
        messages = messages.map((item) =>
          item.id === message.id ? normalizeMessage(message) : item
        );
      },
      onMessageDeleted: (messageId) => {
        messages = messages.filter((item) => item.id !== messageId);
      },
      onMemberJoined: (event) => {
        if (event.conversationId !== conversationId) return;
        loadMembers();
      },
      onMemberRemoved: (event) => {
        if (event.conversationId !== conversationId) return;
        // If the current user was removed, remove from sidebar, close tab, and notify
        if (currentUserId && event.removedUserId === currentUserId) {
          const isDm = conversationType === 'DirectMessage';
          toast.info(isDm ? `Left ${displayName}` : `You were removed from #${displayName}`);
          removeConversation(conversationId);
          removeDirectMessage(conversationId);
          // Refresh sidebar from backend to ensure consistency
          const resolvedTid = tenantId ?? getAuthState().user?.tenantId ?? '';
          if (resolvedTid) {
            loadGlobalConversationsSidebar(resolvedTid);
          }
          if (tabId) {
            tabActions.closeTab(tabId, groupId || undefined);
          }
          // Notify ProjectConversationsPage to clean up its local DM list
          if (isDm && typeof window !== 'undefined') {
            window.dispatchEvent(
              new CustomEvent('sddp:dm-concluded', {
                detail: { conversationId, origin: 'member-removed' },
              })
            );
          }
          onClose?.();
          return;
        }
        loadMembers();
      },
      onConversationClosed: (event) => {
        if (event.conversationId !== conversationId) return;

        channelStatus = 'Concluded';
        onStatusChange?.('Concluded');

        if (Date.now() < suppressClosedToastUntil) return;
        const concludedBy = event.concludedBy?.trim();
        const defaultClosedMessage =
          conversationType === 'DirectMessage'
            ? 'This direct message has been concluded'
            : 'This channel has been concluded';
        toast.info(
          concludedBy
            ? `${concludedBy} concluded this ${conversationType === 'DirectMessage' ? 'direct message' : 'channel'}`
            : defaultClosedMessage
        );
      },
      onConnectionStateChange: (connected) => {
        hubConnected = connected;
        if (connected) {
          hubError = null;
        }
      },
      onReconnected: () => {
        if (subscribed && conversationId === subscriptionConversationId) {
          void loadMessages(
            true,
            () => subscribed && conversationId === subscriptionConversationId
          );
        }
      },
      onError: (error) => {
        hubError = error.message;
      },
    });

    hubService
      .connect()
      .then(() => hubService.joinConversation(conversationId))
      .catch((err) => {
        hubError = err instanceof Error ? err.message : 'Failed to connect to live updates';
      });

    return () => {
      subscribed = false;
      unsubscribe();
      hubService
        .leaveConversation(conversationId)
        .catch((err) => console.warn('[ChannelView] leaveConversation cleanup failed:', err));
    };
  });

  $effect(() => {
    if (!conversationId) return;
    extractingMessage = null;
    extractInitialData = null;
    extractError = null;
  });
</script>

{#snippet evidence(context: ConversationEvidenceContext)}
  <ConversationEvidenceSection {...context} />
{/snippet}

{#snippet headerActions()}
  {#if canConclude}
    <IconButton
      icon="check-circle"
      size="sm"
      variant="success"
      disabled={statusLoading}
      onclick={handleConclude}
      title="Conclude"
    />
  {/if}
  {@render detailActions?.()}
  {#if canCloseFromHeader}
    <IconButton icon="x" size="sm" variant="ghost" title="Close" onclick={handleHeaderClose} />
  {/if}
{/snippet}

<PageShell class={className}>
  <!-- Conversation Header -->
  {#if showHeaderProp}
    <ConversationHeader
      icon={headerIcon}
      title={displayName}
      description={displayDescription}
      byName={creatorName ?? undefined}
      actions={headerActions}
    />
  {/if}

  <PageBody padded={false} scrollable={false} class="flex min-h-0">
    {#if auxiliaryPanel}
      <SidebarDetailLayout
        rightPanel={bodyRightPanel}
        showRightPanel={!!bodyRightPanel}
        rightPanelWidth={bodyRightWidth}
        onRightPanelWidthChange={onBodyRightWidthChange}
        {auxiliaryPanel}
        showAuxiliaryPanel={auxiliaryOpen}
      >
        {@render channelMessages()}
      </SidebarDetailLayout>
    {:else}
      {@render channelMessages()}
    {/if}
  </PageBody>
</PageShell>

{#snippet channelMessages()}
  <!-- Chat area (messages + input) -->
  <div class="flex-1 flex flex-col min-w-0 min-h-0">
    <!-- Channel Status Banner -->
    {#if channelStatus === 'Concluded'}
      <div
        class="flex-shrink-0 flex items-center gap-2 px-4 py-2 bg-[var(--color-warning-50)] border-b border-[var(--color-warning-200)] text-[var(--color-warning-700)]"
      >
        <Icon name="check-circle" size="sm" />
        <span class="text-sm">This channel has been concluded. No new messages can be posted.</span>
      </div>
    {/if}

    {#if canExtractRequirement && extractingMessage}
      <div
        class="flex-shrink-0 border-b border-[var(--color-border-primary)] bg-[var(--color-surface-100)]"
      >
        <div class="flex items-center justify-between px-3 py-2">
          <div>
            <div class="text-sm font-medium text-[var(--color-text-primary)]">
              Extract Requirement
            </div>
            <div class="text-xs text-[var(--color-text-tertiary)]">
              Drafted from a decision in {displayName}
            </div>
          </div>
          <Button variant="ghost" size="sm" onclick={handleCancelExtract}>
            <Icon name="x" size="sm" />
          </Button>
        </div>
        {#if extractError}
          <div class="px-3 pb-2 text-xs text-[var(--color-error-600)]">
            {extractError}
          </div>
        {/if}
        <div class="px-3 pb-4">
          <RequirementForm
            mode="create"
            loading={extractLoading}
            initialData={extractInitialData ?? {}}
            onSubmit={handleExtractSubmit}
          />
        </div>
      </div>
    {/if}
    <!-- Messages Area -->
    <div
      bind:this={messagesContainer}
      use:keepMessageBottomVisible
      class="flex-1 overflow-y-auto p-3 space-y-3 bg-[var(--color-surface-50)]"
    >
      {#if loading && uniqueMessages.length === 0}
        <div class="flex-1 flex items-center justify-center">
          <Spinner size="lg" />
        </div>
      {:else if error && uniqueMessages.length === 0}
        <div class="flex flex-col items-center justify-center h-full text-center">
          <Icon name="alert-circle" size="xl" class="text-[var(--color-text-muted)] mb-3" />
          <p class="text-sm text-[var(--color-text-muted)]">{error}</p>
        </div>
      {:else if hubError && uniqueMessages.length === 0}
        <div class="flex flex-col items-center justify-center h-full text-center">
          <Icon name="wifi-off" size="xl" class="text-[var(--color-text-muted)] mb-3" />
          <p class="text-sm text-[var(--color-text-muted)]">{hubError}</p>
        </div>
      {:else}
        {#if hasMore}
          <Button
            variant="unstyled"
            class="w-full py-2 text-sm text-[var(--color-accent-text)]
                hover:bg-[var(--color-surface-200)] rounded transition-colors"
            onclick={handleLoadMore}
          >
            Load earlier messages
          </Button>
        {/if}

        {#each uniqueMessages as message, index (message.id)}
          <MessageBubble
            {evidence}
            {tenantId}
            {message}
            messages={uniqueMessages}
            {viewMode}
            {projectId}
            isOwn={currentUserId ? message.sender?.id === currentUserId : false}
            isLast={index === uniqueMessages.length - 1}
            onExtractRequirement={canExtractRequirement ? handleExtractRequirement : undefined}
            onAskAi={aiRun.canAsk ? aiRun.ask : undefined}
            onRequestMemberReply={memberReplies.canRequest(message)
              ? memberReplies.requestSaved
              : undefined}
            onEdit={!isChannelReadOnly ? handleEditMessage : undefined}
            onDelete={!isChannelReadOnly ? handleDeleteMessage : undefined}
            {currentUserRole}
          />
        {/each}

        {#if uniqueMessages.length === 0}
          <div class="flex flex-col items-center justify-center h-full text-center">
            <Icon name="message-circle" size="xl" class="text-[var(--color-text-muted)] mb-3" />
            <p class="text-sm text-[var(--color-text-muted)]">
              No messages yet. Start the conversation!
            </p>
          </div>
        {/if}
      {/if}
    </div>

    <ConversationAiRunPanel run={aiRun} />
    {#if memberReplies.status}<p
        role="status"
        class="px-4 py-2 text-xs text-[var(--color-text-secondary)]"
      >
        {memberReplies.status}
      </p>{/if}
    {#if memberReplies.statusItems.length}
      <details class="px-4 py-2 text-xs text-[var(--color-text-secondary)]">
        <summary>AI reply status</summary>
        <p>
          Recent and tracked requests. Completed means generation finished, not verified accuracy.
        </p>
        <ul aria-label="AI reply statuses">
          {#each memberReplies.statusItems as reply (reply.id)}
            <li class="py-1">
              <span>{reply.displayName}: {reply.label}</span>
              {#if reply.delivery}<span> {reply.delivery}</span>{/if}
              {#if reply.errorCode}<span> ({reply.errorCode})</span>{/if}
              {#if reply.action}
                {@const action = reply.action}
                <a
                  href={action.path}
                  class="ml-2 text-[var(--color-accent-text)] underline"
                  onclick={(event) => openMemberReplyAction(event, action.path)}>{action.label}</a
                >
              {/if}
            </li>
          {/each}
        </ul>
      </details>
    {/if}
    {#each memberReplies.cancellableReplies as reply (reply.id)}
      <Button
        variant="ghost"
        size="sm"
        disabled={memberReplies.isCancelling(reply.id)}
        onclick={() => memberReplies.cancel(reply.id)}
      >
        {memberReplies.isCancelling(reply.id) ? 'Cancelling' : 'Cancel'}
        {reply.displayName} reply
      </Button>
    {/each}
    {#if memberReplies.error}<p
        role="alert"
        class="px-4 py-2 text-xs text-[var(--color-error-600)]"
      >
        {memberReplies.error}
      </p>{/if}
    {#if memberReplies.canRetryRequest}
      <Button variant="ghost" size="sm" onclick={memberReplies.retryRequest}
        >Retry AI request</Button
      >
    {/if}
    {#if memberReplies.canRetryDelivery}
      <Button variant="ghost" size="sm" onclick={memberReplies.retryDelivery}>
        Reload AI member replies
      </Button>
    {/if}

    <!-- Message Input (hidden for concluded/readonly channels) -->
    {#if !isChannelReadOnly}
      <div class="flex-shrink-0 bg-[var(--color-surface-50)]">
        {#if memberCodeProposalComposer && memberReplyConversationId && projectId}
          <EditionSlot
            load={memberCodeProposalComposer}
            props={{
              tenantId: tenantId ?? getAuthState().user?.tenantId ?? '',
              projectId,
              conversationId: memberReplyConversationId,
              enabled: memberReplies.canPropose,
              disabled: sending,
              onSubmit: submitMemberProposal,
            }}
          />
        {/if}
        <MessageInput
          onSubmit={handleSendMessage}
          onTypingStart={handleTypingStart}
          onTypingStop={handleTypingStop}
          placeholder="Message #{displayName}"
          {draftKey}
          disabled={sending}
        />
      </div>
    {:else if isReadOnlyProp}
      <div
        class="border-t border-[var(--color-border-primary)] bg-[var(--color-surface-100)] px-4 py-2"
      >
        <p class="text-xs text-[var(--color-text-muted)] text-center">
          <Icon name="eye" size="xs" class="inline-block mr-1 align-text-bottom" />
          Read-only view
        </p>
      </div>
    {/if}
  </div>

  <!-- Participants Panel (right side, resizable) — hidden when external right panel is used -->
  {#if !hideParticipantPanel}
    <div class="relative z-10 flex-shrink-0">
      <ResizeHandle
        orientation="vertical"
        isResizing={isParticipantsResizing}
        onpointerdown={handleParticipantsResizeStart}
        ariaLabel="Resize participants panel"
      />
    </div>
    <div
      class="flex-shrink-0 border-l border-[var(--color-border-primary)]"
      class:participants-resizing={isParticipantsResizing}
      style="width: {participantsPanelWidth}px"
    >
      <ParticipantsPanel
        channel={channelDetail}
        {currentUserId}
        tenantId={tenantId ?? ''}
        projectId={projectId ?? ''}
        {memberExtension}
        {conversationId}
        {linkedRequirements}
        {isDirectMessage}
        readonly={isReadOnlyProp}
        {onSendInvitation}
        onRemoveMember={isReadOnlyProp ? undefined : handleRemoveMember}
        onLinkedRequirementClick={handleLinkedRequirementClick}
        class="h-full"
      />
    </div>
  {/if}
{/snippet}

<style>
  .participants-resizing {
    will-change: width;
    pointer-events: none;
    user-select: none;
  }
</style>
