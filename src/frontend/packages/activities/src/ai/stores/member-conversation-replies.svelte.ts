import type { Message } from '../../conversations/types';
import { editionSlot } from '../../edition/registry';

export type MemberReplyScope = () => {
  tenantId: string;
  projectId: string;
  conversationId: string;
  readonly: boolean;
};
export type MemberReplyReload = (
  isCurrent: () => boolean,
  outputIds: readonly string[]
) => Promise<readonly { id: string }[]>;

/** No AI members reply without the edition's implementation. */
function createNoMemberReplies(_scope: MemberReplyScope, _reload: MemberReplyReload) {
  return {
    sent: async (_message: Message) => {},
    requestSaved: async (_message: Message) => {},
    canRequest: (_message: Message) => false,
    canPropose: false,
    cancel: async (_id: string) => {},
    isCancelling: (_id: string) => false,
    cancellableReplies: [] as { id: string; displayName: string }[],
    statusItems: [] as {
      id: string;
      displayName: string;
      state: string;
      label: string;
      delivery: string;
      errorCode: string | null;
      action?: { label: string; path: string };
    }[],
    canRetryRequest: false,
    retryRequest: async () => {},
    decorate: (message: Message) => message,
    status: '',
    error: '',
    canRetryDelivery: false,
    retryDelivery: async () => {},
  };
}

export type MemberConversationReplies = ReturnType<typeof createNoMemberReplies>;

export function createMemberConversationReplies(
  scope: MemberReplyScope,
  reload: MemberReplyReload
): MemberConversationReplies {
  return (
    editionSlot('createMemberConversationReplies')?.(scope, reload) ??
    createNoMemberReplies(scope, reload)
  );
}
