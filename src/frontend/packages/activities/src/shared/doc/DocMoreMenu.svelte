<!--
  DocMoreMenu — the more (⋮) menu for detail headers that had none, holding the Doc entry.
  Same trigger and menu shape as the other detail views' more menus.
-->
<script lang="ts">
  import { IconButton } from '@sddp/ui';
  import { Dropdown } from '@sddp/shell';
  import DocMenuItem from './DocMenuItem.svelte';

  interface Props {
    projectId: string;
    kind: string;
    id: string;
    version?: string | number | null;
    query?: Record<string, string>;
  }

  let { projectId, kind, id, version = null, query = {} }: Props = $props();
</script>

<Dropdown position="bottom-right">
  {#snippet trigger({ toggle, open })}
    <IconButton
      onclick={toggle}
      ariaHasPopup
      ariaExpanded={open}
      icon="more-vertical"
      variant="ghost"
      size="sm"
      title="More actions"
    />
  {/snippet}
  <div class="py-1 min-w-[160px]">
    <DocMenuItem {projectId} {kind} {id} {version} {query} />
  </div>
</Dropdown>
