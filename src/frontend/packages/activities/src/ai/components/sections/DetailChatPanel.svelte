<script lang="ts">
  import { editionSlot, type DetailChatHandle } from '../../../edition/registry';

  let { chat }: { chat: DetailChatHandle } = $props();
  const load = editionSlot('DetailChatPanel');
</script>

{#if load}
  {#await load() then { default: Panel }}
    <Panel {chat} />
  {/await}
{/if}
