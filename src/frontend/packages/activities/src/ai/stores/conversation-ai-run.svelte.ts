import type { Message } from '../../conversations/types';
import { editionSlot } from '../../edition/registry';
import { createResourceAiCapability } from './resource-ai-capability.svelte';

export type ConversationAiScope = () => {
  tenantId: string;
  projectId: string;
  containerType: 'conversation' | 'topic';
  containerId: string;
  readonly?: boolean;
};
export type ConversationAiReload = (
  isCurrent: () => boolean,
  outputId?: string
) => Promise<readonly { id: string }[]>;

/** Availability only: asking the AI needs the edition's implementation. */
function createAvailabilityOnlyRun(scope: ConversationAiScope, _reload: ConversationAiReload) {
  const capability = createResourceAiCapability(scope);
  return {
    get view() {
      return capability.view('ai.conversation');
    },
    refreshAvailability: capability.refresh,
    canAsk: false,
    ask: async (_message: Message) => {},
  };
}

export type ConversationAiRun = ReturnType<typeof createAvailabilityOnlyRun>;

export function createConversationAiRun(
  scope: ConversationAiScope,
  reload: ConversationAiReload
): ConversationAiRun {
  return (
    editionSlot('createConversationAiRun')?.(scope, reload) ??
    createAvailabilityOnlyRun(scope, reload)
  );
}
