<script lang="ts">
  import { editionSlot } from '../../../edition/registry';

  let { projectId, chatKey }: { projectId: string; chatKey: string } = $props();
  const load = editionSlot('SavedDetailChatPage');
</script>

{#if load}
  {#await load() then { default: Page }}
    <Page {projectId} {chatKey} />
  {/await}
{/if}
