<script lang="ts">
  import EditionSlot from '../../../edition/EditionSlot.svelte';
  import { editionSlot, type ProjectToolsExtensionProps } from '../../../edition/registry';

  // Project tools beyond the shared ones exist only where the edition provides them.
  let props: ProjectToolsExtensionProps = $props();
</script>

<EditionSlot load={editionSlot('ProjectToolsExtension')} {props} />
