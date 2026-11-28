<script lang="ts">
  import { editionSlot, type AiMembersPanelProps } from '../../../edition/registry';

  // The AI member list exists only where the edition provides it. `selected` is bound through.
  let { selected = $bindable(''), ...rest }: AiMembersPanelProps = $props();
  const load = editionSlot('AiMembersPanel');
</script>

{#if load}
  {#await load() then { default: Panel }}
    <Panel {...rest} bind:selected />
  {/await}
{/if}
