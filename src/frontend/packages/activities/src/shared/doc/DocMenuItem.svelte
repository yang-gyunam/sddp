<!--
  DocMenuItem — the "Doc" entry of a detail view's more (⋮) menu. Opens the item as an A4 Doc tab
  at /project/{projectId}/doc/{kind}/{id}?version={revision}.
-->
<script lang="ts">
  import { Button, Icon } from '@sddp/ui';
  import { RouterService } from '@sddp/shell';
  import { docPath } from './doc-blocks';

  interface Props {
    projectId: string;
    kind: string;
    id: string;
    /** The revision on screen; omitted for kinds without revisions. */
    version?: string | number | null;
    /** Extra query parameters (for example an Effort period). */
    query?: Record<string, string>;
  }

  let { projectId, kind, id, version = null, query = {} }: Props = $props();

  function open(): void {
    const path = docPath(projectId, kind, id, version == null ? undefined : String(version));
    const extra = new URLSearchParams(query).toString();
    RouterService.navigate(extra ? `${path}${path.includes('?') ? '&' : '?'}${extra}` : path);
  }
</script>

<Button
  variant="unstyled"
  onclick={open}
  class="w-full text-left px-3 py-1.5 text-xs font-medium hover:bg-[var(--color-surface-200)] transition-colors text-[var(--color-text-primary)] flex items-center gap-2"
>
  <Icon name="file-text" size="xs" />
  Doc
</Button>
