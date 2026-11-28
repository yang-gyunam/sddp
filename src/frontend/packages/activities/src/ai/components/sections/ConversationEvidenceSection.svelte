<script lang="ts">
  import EditionSlot from '../../../edition/EditionSlot.svelte';
  import { editionSlot } from '../../../edition/registry';
  import type { ConversationEvidenceContext } from '../../types/evidence.types';
  import { parseEvidenceReferences } from '../../utils/conversation-evidence';
  import ConversationEvidence from '../idioms/ConversationEvidence.svelte';

  let context: ConversationEvidenceContext = $props();
</script>

<!-- Shared: the references as read-only items. The edition can open their sources. -->
<EditionSlot load={editionSlot('ConversationEvidenceSection')} props={context}>
  {#snippet fallback()}
    <ConversationEvidence
      items={parseEvidenceReferences(context.references)}
      compactUnresolved={context.compactUnresolved ?? false}
      canLoad={false}
      visible={false}
      selected={null}
      source={null}
      loading={false}
      failed={false}
      onselect={() => {}}
      onclose={() => {}}
    />
  {/snippet}
</EditionSlot>
