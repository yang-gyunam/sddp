<!--
  EntityImportPage — editor tab that previews a YAML or Markdown file exported by SDDP against a saved
  project item and applies it as a normal update. Opened from the item's more menu at
  /project/{projectId}/import/{kind}/{id}. Nothing is saved until Apply. The saved item can also be
  downloaded here as YAML or Markdown, so export → edit → import happens in one tab.
-->
<script lang="ts">
  import { onDestroy, untrack } from 'svelte';
  import { Button, FileInput, Icon, IconButton, Spinner, Table, Textarea } from '@sddp/ui';
  import { getTabState, setTabState, SurfaceCard } from '@sddp/shell';
  import { getAuthState } from '@sddp/shell/auth';
  import DetailHeader from '../../../shared/components/idioms/DetailHeader.svelte';
  import DetailTitle from '../../../shared/components/idioms/DetailTitle.svelte';
  import { diagramFileContent as fileContent } from '../../../diagrams/services/DiagramService';
  import { ApiRequestError } from '../../../shared/api/fetchWithAuth';
  import {
    contentFileName,
    contentFormat,
    downloadText,
    previewText,
    type ContentFormat,
  } from '../../../shared/content/content-import';
  import type { ImportTarget } from '../../../shared/content/import-types';
  import { IMPORT_ADAPTERS, isImportKind } from '../../import/import-sources';

  interface Props {
    projectId: string;
    kind: string;
    id: string;
    tabId?: string;
  }

  let { projectId, kind, id, tabId = '' }: Props = $props();

  interface Preview {
    targetId: string;
    expectedVersion: string;
    expectedUpdatedAt?: string;
    content: unknown;
    diagnostics: string[];
  }

  interface ImportTabState {
    text: string;
    preview: Preview | null;
  }

  const adapter = $derived(isImportKind(kind) ? IMPORT_ADAPTERS[kind] : undefined);
  const tenantId = $derived(getAuthState().user?.tenantId ?? '');
  const scope = $derived(`${tenantId}/${projectId}/${kind}/${id}`);
  const context = $derived({ tenantId, projectId });

  let item = $state<unknown>(null);
  let loadError = $state('');
  let text = $state('');
  let preview = $state<Preview | null>(null);
  let busy = $state(false);
  let pastePending = $state(false);
  let error = $state('');
  let applied = $state('');
  let warning = $state('');
  let request = 0;
  let loadRequest = 0;
  let pasteTimer: ReturnType<typeof setTimeout> | undefined;

  const target = $derived(adapter && item ? adapter.target(item) : null);
  const versionSuffix = (item: ImportTarget) =>
    item.versionLabel ? ` ${item.versionLabel}` : item.version ? ` v${item.version}` : '';
  const rows = $derived(adapter && item && preview ? adapter.rows(item, preview.content) : []);
  const changed = $derived(rows.filter((row) => row.changed));
  const canApply = $derived(
    !!target &&
      !!preview &&
      preview.targetId === target.id &&
      preview.expectedVersion === target.version &&
      preview.expectedUpdatedAt === target.updatedAt &&
      target.editable &&
      changed.length > 0 &&
      !busy
  );

  // Restore the tab's text and preview, then load the item for this scope.
  let loadedScope = '';
  $effect(() => {
    const key = scope;
    if (!tenantId || key === loadedScope) return;
    loadedScope = key;
    untrack(() => {
      clearTimeout(pasteTimer);
      request++;
      busy = false;
      pastePending = false;
      item = null;
      error = '';
      applied = '';
      warning = '';
      const saved = tabId ? getTabState<ImportTabState>(tabId) : undefined;
      text = saved?.text ?? '';
      preview = saved?.preview ?? null;
      void loadItem(key);
    });
  });
  onDestroy(() => clearTimeout(pasteTimer));

  $effect(() => {
    if (!tabId) return;
    setTabState<ImportTabState>(tabId, { text, preview });
  });

  async function loadItem(key: string): Promise<void> {
    const current = ++loadRequest;
    loadError = '';
    if (!adapter) {
      loadError = `Import is not available for "${kind}".`;
      return;
    }
    try {
      const loaded = await adapter.load(context, id);
      if (current === loadRequest && key === scope) item = loaded;
    } catch (e) {
      if (current === loadRequest && key === scope)
        loadError = e instanceof Error ? e.message : `The ${adapter.noun} could not be loaded.`;
    }
  }

  async function decode(file?: File): Promise<void> {
    clearTimeout(pasteTimer);
    pastePending = false;
    if (!adapter || !item || (!file && !text.trim())) return;
    const saved = item;
    const savedTarget = adapter.target(saved);
    const key = scope;
    const current = ++request;
    busy = true;
    preview = null;
    error = '';
    applied = '';
    warning = '';
    try {
      const format = contentFormat(file ? { fileName: file.name } : { text });
      const body = file ? await fileContent(file) : { text };
      const decoded = await adapter.decode(context, format, body);
      if (current !== request || key !== scope) return;
      preview = {
        targetId: savedTarget.id,
        expectedVersion: savedTarget.version,
        expectedUpdatedAt: savedTarget.updatedAt,
        content: decoded.content,
        diagnostics: adapter.diagnostics(decoded, saved),
      };
    } catch (e) {
      if (current !== request || key !== scope) return;
      preview = null;
      error = e instanceof Error ? e.message : 'The file could not be read.';
    } finally {
      if (current === request) busy = false;
    }
  }

  function onPaste(): void {
    clearTimeout(pasteTimer);
    preview = null;
    error = '';
    applied = '';
    warning = '';
    pastePending = true;
    pasteTimer = setTimeout(() => void decode(), 400);
  }

  async function apply(): Promise<void> {
    if (!adapter || !preview || !item || !canApply) return;
    const key = scope;
    const current = ++request;
    const source = item;
    const activeAdapter = adapter;
    const activeContext = context;
    busy = true;
    error = '';
    warning = '';
    try {
      const result = await activeAdapter.apply(
        activeContext,
        source,
        preview.content,
        preview.expectedVersion,
        preview.expectedUpdatedAt
      );
      if (current !== request || key !== scope) return;
      item = result.item;
      const saved = adapter.target(result.item);
      applied = `Applied to ${saved.code}${versionSuffix(saved)}.`;
      warning = result.warning ?? '';
    } catch (e) {
      if (current !== request || key !== scope) return;
      if (
        e instanceof ApiRequestError &&
        e.status === 409 &&
        (!activeAdapter.versionConflictCode || e.errorCode === activeAdapter.versionConflictCode)
      ) {
        preview = null;
        error = `This ${activeAdapter.noun} changed after the preview was made. Nothing was saved.`;
        try {
          const latest = activeAdapter.reload
            ? await activeAdapter.reload(activeContext, source)
            : await activeAdapter.load(activeContext, activeAdapter.target(source).id);
          if (current !== request || key !== scope) return;
          item = latest;
          error += ' Choose the file again or paste the text again to preview the latest version.';
        } catch {
          if (current !== request || key !== scope) return;
          item = null;
          loadError = `${error} Close and reopen this import tab to try again.`;
        }
      } else {
        error = e instanceof Error ? e.message : 'Failed to apply the import.';
      }
    } finally {
      if (current === request) busy = false;
    }
  }

  async function download(format: ContentFormat): Promise<void> {
    if (!adapter || !item || !target || pastePending) return;
    const key = scope;
    const current = ++request;
    busy = true;
    error = '';
    try {
      const output = await adapter.encode(context, format, item);
      if (current !== request || key !== scope) return;
      downloadText(output, contentFileName(target.code, adapter.fileKind, format), format);
    } catch (e) {
      if (current === request && key === scope)
        error = e instanceof Error ? e.message : 'The export failed.';
    } finally {
      if (current === request) busy = false;
    }
  }
</script>

<div class="flex flex-col h-full min-h-0" data-testid="entity-import-page">
  <DetailHeader>
    {#snippet leading()}
      <Icon name="upload" size="md" class="text-[var(--color-info-600)]" />
    {/snippet}
    <DetailTitle title="Import" code={target?.code} />
    {#snippet actions()}
      <IconButton
        icon="check"
        variant="success"
        size="sm"
        title="Apply import"
        disabled={!canApply}
        onclick={() => void apply()}
      />
    {/snippet}
  </DetailHeader>

  <div class="flex-1 overflow-y-auto p-4 space-y-4">
    {#if loadError}
      <p class="text-sm text-[var(--color-error)]" role="alert">{loadError}</p>
    {:else if !adapter || !target}
      <div class="flex justify-center py-8"><Spinner size="lg" /></div>
    {:else}
      <p class="text-sm text-[var(--color-text-secondary)]">
        Choose a YAML or Markdown file exported by SDDP, or paste its text. The changes appear
        below; nothing is saved until you apply them to <span class="font-mono">{target.code}</span
        >{versionSuffix(target)}.
      </p>
      <SurfaceCard class="space-y-3">
        <div class="flex flex-wrap items-center gap-2">
          <span class="text-xs text-[var(--color-text-secondary)]">
            Export the saved {adapter.noun}:
          </span>
          <Button
            size="sm"
            variant="secondary"
            disabled={busy || pastePending}
            onclick={() => void download('yaml')}>Download YAML</Button
          >
          <Button
            size="sm"
            variant="secondary"
            disabled={busy || pastePending}
            onclick={() => void download('markdown')}>Download Markdown</Button
          >
        </div>
        <FileInput
          label="Import file"
          accept=".yaml,.yml,.md,.markdown,text/yaml,application/yaml,text/markdown"
          disabled={busy}
          onselect={(files) => {
            if (files[0]) void decode(files[0]);
          }}
        />
        <Textarea
          label="Or paste YAML / Markdown"
          bind:value={text}
          rows={5}
          disabled={busy}
          oninput={onPaste}
        />
      </SurfaceCard>

      {#if busy}
        <div class="flex justify-center py-2"><Spinner size="sm" /></div>
      {/if}
      {#if error}
        <p class="text-sm text-[var(--color-error)]" role="alert">{error}</p>
      {/if}
      {#if applied}
        <p class="text-sm text-[var(--color-success-600)]" role="status">{applied}</p>
      {/if}
      {#if warning}
        <p class="text-sm text-[var(--color-warning-600)]" role="alert">{warning}</p>
      {/if}

      {#if preview}
        {#if preview.diagnostics.length > 0}
          <ul
            class="text-xs text-[var(--color-text-secondary)] list-disc pl-4"
            aria-label="Import diagnostics"
          >
            {#each preview.diagnostics as diagnostic (diagnostic)}
              <li>{diagnostic}</li>
            {/each}
          </ul>
        {/if}
        {#if !target.editable}
          <p class="text-sm text-[var(--color-warning-600)]" role="status">
            {adapter.notEditable}
          </p>
        {/if}
        <p class="text-sm" role="status">
          {changed.length === 0
            ? `The file matches this ${adapter.noun}. There is nothing to apply.`
            : `${changed.length} field(s) change; ${rows.length - changed.length} unchanged.`}
        </p>
        {#if changed.length > 0}
          <Table label="Import changes" class="text-xs">
            {#snippet header()}
              <tr>
                <th scope="col" class="w-40">Field</th>
                <th scope="col">Current</th>
                <th scope="col">From file</th>
              </tr>
            {/snippet}
            {#each changed as row (row.key)}
              <tr class="align-top">
                <th scope="row" class="text-left font-medium">{row.label}</th>
                <td class="whitespace-pre-wrap break-words font-mono">{previewText(row.current)}</td
                >
                <td class="whitespace-pre-wrap break-words font-mono"
                  >{previewText(row.incoming)}</td
                >
              </tr>
            {/each}
          </Table>
        {/if}
      {/if}
    {/if}
  </div>
</div>
