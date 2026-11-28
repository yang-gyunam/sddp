<script lang="ts">
  import EditionSlot from '../../../edition/EditionSlot.svelte';
  import { editionSlot, type ConversationCandidateModalProps } from '../../../edition/registry';

  // The member instruction panel exists only where the edition provides it.
  let props: ConversationCandidateModalProps = $props();
</script>

<EditionSlot load={editionSlot('ConversationCandidateModal')} {props} />
