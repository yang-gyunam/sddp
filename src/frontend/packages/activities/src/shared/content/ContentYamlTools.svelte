<!--
  ContentYamlTools — collapsed "YAML import / export" section at the top of an item form.
  Filling the form never saves it; the form's own save button does. The form supplies how to fill
  itself from a decoded file (returning diagnostics, or null when the user cancelled) and how to export.
-->
<script lang="ts">
  import { Button, FileInput, Textarea } from '@sddp/ui';
  import { SurfaceCard } from '@sddp/shell';
  import { diagramFileContent as yamlFileContent } from '../../diagrams/services/DiagramService';
  import type { ContentBody } from './content-import';

  interface Props {
    /** Label of the paste box, e.g. "Spec YAML". */
    label: string;
    testId?: string;
    /** The form is saving: filling waits. */
    disabled?: boolean;
    /** Decode the body and fill the form. Returns diagnostics, or null when the user cancelled. */
    onFill: (body: ContentBody) => Promise<string[] | null>;
    /** Encode the current form values and download them. */
    onExport?: () => Promise<void>;
  }

  let { label, testId, disabled = false, onFill, onExport }: Props = $props();

  let text = $state('');
  let busy = $state(false);
  let error = $state('');
  let diagnostics = $state<string[]>([]);

  async function fill(file?: File): Promise<void> {
    if (busy || disabled) return;
    busy = true;
    error = '';
    try {
      const body = file ? await yamlFileContent(file) : { text };
      const result = await onFill(body);
      if (result === null) return;
      diagnostics = result;
      if (!file) text = '';
    } catch (e) {
      error = e instanceof Error ? e.message : 'Invalid YAML';
    } finally {
      busy = false;
    }
  }

  async function exportYaml(): Promise<void> {
    if (busy || !onExport) return;
    busy = true;
    error = '';
    try {
      await onExport();
    } catch (e) {
      error = e instanceof Error ? e.message : 'Failed to export YAML';
    } finally {
      busy = false;
    }
  }
</script>

<details class="text-sm" data-testid={testId}>
  <summary class="cursor-pointer text-[var(--color-text-secondary)]">
    {onExport ? 'YAML import / export' : 'YAML import'}
  </summary>
  <SurfaceCard class="space-y-2 mt-2">
    <Textarea
      {label}
      bind:value={text}
      rows={6}
      disabled={busy}
      hint="Paste YAML exported by SDDP, or choose a file. Filling the form does not save it."
    />
    <FileInput
      label="Import YAML file"
      accept=".yaml,.yml,text/yaml,application/yaml"
      disabled={busy || disabled}
      onselect={(files) => {
        if (files[0]) void fill(files[0]);
      }}
    />
    <div class="flex flex-wrap gap-2">
      <Button size="sm" disabled={busy || disabled || !text.trim()} onclick={() => void fill()}
        >Fill form from YAML</Button
      >
      {#if onExport}
        <Button size="sm" variant="secondary" disabled={busy} onclick={() => void exportYaml()}
          >Download YAML</Button
        >
      {/if}
    </div>
    {#if error}
      <p class="text-xs text-[var(--color-error)]" role="alert">{error}</p>
    {/if}
    {#if diagnostics.length > 0}
      <ul
        class="text-xs text-[var(--color-text-secondary)] list-disc pl-4"
        aria-label="YAML diagnostics"
      >
        {#each diagnostics as diagnostic (diagnostic)}
          <li>{diagnostic}</li>
        {/each}
      </ul>
    {/if}
  </SurfaceCard>
</details>
