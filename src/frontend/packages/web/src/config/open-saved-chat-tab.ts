import { editionSlot } from '@sddp/activities/edition';

/** Opens a saved AI chat link in a tab when the edition provides saved chats; otherwise declines. */
export function openSavedChatTab(
  canonicalPath: string,
  canAccess: (projectId: string) => boolean,
  openAccessDeniedTab: (
    title: string,
    icon: string,
    path: string,
    menu: string,
    message: string
  ) => void
): boolean {
  return editionSlot('openSavedChatTab')?.(canonicalPath, canAccess, openAccessDeniedTab) ?? false;
}
