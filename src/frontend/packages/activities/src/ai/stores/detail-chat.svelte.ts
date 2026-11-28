import { editionSlot, type DetailChatHandle, type DetailChatTarget } from '../../edition/registry';

const unavailable: DetailChatHandle = {
  visible: false,
  open: false,
  toggle() {},
  close() {},
};

/** The entity's AI chat when the edition provides one; otherwise a chat that never shows. */
export function createDetailChat(target: () => DetailChatTarget | undefined): DetailChatHandle {
  return editionSlot('createDetailChat')?.(target) ?? unavailable;
}
