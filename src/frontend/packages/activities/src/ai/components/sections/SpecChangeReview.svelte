<script lang="ts">
  import EditionSlot from '../../../edition/EditionSlot.svelte';
  import { editionSlot, type SpecChangeReviewProps } from '../../../edition/registry';

  // The AI change review exists only where the edition provides it.
  let props: SpecChangeReviewProps = $props();
</script>

<EditionSlot load={editionSlot('SpecChangeReview')} {props} />
