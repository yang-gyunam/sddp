<!--
  ImportMenuItem — the "Import YAML / Markdown…" entry of a detail view's more (⋮) menu. Opens the
  import tab at /project/{projectId}/import/{kind}/{id}. Callers show it only when the item is editable.
-->
<script lang="ts">
  import { Button, Icon } from '@sddp/ui';
  import { RouterService } from '@sddp/shell';
  import { importPath } from './content-import';

  interface Props {
    projectId: string;
    kind: string;
    id: string;
  }

  let { projectId, kind, id }: Props = $props();
</script>

<Button
  variant="unstyled"
  onclick={() => RouterService.navigate(importPath(projectId, kind, id))}
  class="w-full text-left px-3 py-1.5 text-xs font-medium hover:bg-[var(--color-surface-200)] transition-colors text-[var(--color-text-primary)] flex items-center gap-2"
>
  <Icon name="upload" size="xs" />
  Import YAML / Markdown…
</Button>
