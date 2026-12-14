import { get } from 'svelte/store';
import { tabActions, tabsStore } from '@sddp/shell/stores';

/**
 * Closes every tab that shows a discarded project.
 *
 * A forced close, as for a conversation ended elsewhere: the project no longer exists, so its
 * tabs have nothing to save and every request they make is refused.
 */
export function closeProjectTabs(projectId: string): number {
  if (!projectId) return 0;
  const projectPath = `/project/${encodeURIComponent(projectId)}`;
  const doomed: Array<{ tabId: string; groupId: string }> = [];
  for (const group of get(tabsStore).groups) {
    for (const tab of group.tabs) {
      const shown = (tab.props as Record<string, unknown> | undefined)?.['projectId'];
      if (
        shown === projectId ||
        tab.path === projectPath ||
        tab.path?.startsWith(`${projectPath}/`)
      ) {
        doomed.push({ tabId: tab.id, groupId: group.id });
      }
    }
  }
  for (const { tabId, groupId } of doomed) tabActions.closeTab(tabId, groupId);
  return doomed.length;
}
