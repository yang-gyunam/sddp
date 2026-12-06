<!--
  EntityDocPage — editor tab that shows any project item as an A4 Doc. Opened at
  /project/{projectId}/doc/{kind}/{id}?version={revision}. Read-only in every status.
-->
<script lang="ts">
  import { untrack } from 'svelte';
  import { Icon, Spinner } from '@sddp/ui';
  import { getAuthState } from '@sddp/shell/auth';
  import DetailHeader from '../../../shared/components/idioms/DetailHeader.svelte';
  import DetailTitle from '../../../shared/components/idioms/DetailTitle.svelte';
  import DocView from '../../../shared/doc/DocView.svelte';
  import type { LoadedDoc } from '../../../shared/doc/doc-types';
  import { DOC_LOADERS, isDocKind } from '../../doc/doc-sources';

  interface Props {
    projectId: string;
    kind: string;
    id: string;
    /** The revision the link asked for (`?version=`). */
    requestedVersion?: string;
    /** Other query parameters of the Doc path (for example an Effort period). */
    query?: Record<string, string>;
    tabId?: string;
  }

  let { projectId, kind, id, requestedVersion = '', query = {}, tabId }: Props = $props();

  const tenantId = $derived(getAuthState().user?.tenantId ?? '');
  const scope = $derived(JSON.stringify([tenantId, projectId, kind, id, requestedVersion, query]));

  let doc = $state<LoadedDoc | null>(null);
  let error = $state('');
  let request = 0;

  let loadedScope = '';
  $effect(() => {
    const key = scope;
    if (!tenantId || key === loadedScope) return;
    loadedScope = key;
    untrack(() => void load(key));
  });

  async function load(key: string): Promise<void> {
    const current = ++request;
    doc = null;
    error = '';
    const loader = isDocKind(kind) ? DOC_LOADERS[kind] : undefined;
    if (!loader) {
      error = `Doc is not available for "${kind}".`;
      return;
    }
    try {
      const loaded = await loader({ tenantId, projectId, id, version: requestedVersion, query });
      if (current === request && key === scope) doc = loaded;
    } catch (e) {
      if (current === request && key === scope)
        error = e instanceof Error ? e.message : 'The document could not be loaded.';
    }
  }

  const banner = $derived(
    doc && requestedVersion && requestedVersion !== doc.revision
      ? `${doc.describeRevision(requestedVersion)} was requested, but showing ${doc.describeRevision(doc.revision)}.${doc.staleNote ? ` ${doc.staleNote}` : ''}`
      : null
  );
</script>

<div class="flex flex-col h-full min-h-0" data-testid="entity-doc-page">
  <DetailHeader>
    {#snippet leading()}
      <Icon name="file-text" size="md" class="text-[var(--color-info-600)]" />
    {/snippet}
    <DetailTitle title="Doc" code={doc?.code} />
  </DetailHeader>

  {#if error}
    <p class="m-4 text-sm text-[var(--color-error)]" role="alert">{error}</p>
  {:else if !doc}
    <div class="flex justify-center py-10"><Spinner size="lg" /></div>
  {:else}
    {@const current = doc}
    <div class="flex-1 min-h-0">
      <DocView
        {tabId}
        content={current.content}
        buildKey={current.buildKey}
        headerLeft={`${current.code} · ${current.title}`}
        headerRight={current.kindLabel}
        footerLeft={current.footer}
        {banner}
      />
    </div>
  {/if}
</div>
