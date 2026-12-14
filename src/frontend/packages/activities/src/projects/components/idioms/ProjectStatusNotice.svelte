<script lang="ts">
  /**
   * Says why content cannot be added to a project that is not Active. The server refuses those
   * writes (409 PROJECT_NOT_ACTIVE); this tells the user before they try and where to change it.
   */
  import { Icon } from '@sddp/ui';
  import { projectStore } from '../../stores/project.store';
  import type { ProjectStatus } from '../../types/project.types';

  let { projectId }: { projectId: string } = $props();

  const MESSAGES: Partial<Record<ProjectStatus, string>> = {
    planning: 'This project is in planning. Initialize it in project settings to add content.',
    concluded:
      'This project is concluded and read-only. Reopen it in project settings to make changes.',
    archived: 'This project is archived and read-only.',
  };

  const status = $derived(
    $projectStore.projects.find((project) => project.id === projectId)?.status
  );
  const message = $derived(status ? MESSAGES[status] : undefined);
</script>

{#if message}
  <div
    class="flex items-center gap-2 px-4 py-2 text-xs text-[var(--color-text-muted)] border-b border-[var(--color-border)]"
    role="status"
    data-testid="project-status-notice"
  >
    <Icon name="info" size="sm" />
    <span>{message}</span>
  </div>
{/if}
