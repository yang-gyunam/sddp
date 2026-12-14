<script lang="ts">
  import { onDestroy } from 'svelte';
  import { Button, Table } from '@sddp/ui';
  import {
    AccessDeniedError,
    ApiRequestError,
    fetchWithAuth,
  } from '../../../shared/api/fetchWithAuth';

  type Kind = 'backup' | 'verify';
  type Job = {
    id: string;
    kind: Kind;
    generationId: string;
    requestedAt: string;
    state: 'queued' | 'running' | 'succeeded' | 'failed' | 'interrupted';
    failure?: string;
  };

  const endpoint = '/admin/recovery-jobs';
  const stateLabels: Record<Job['state'], string> = {
    queued: 'Queued',
    running: 'Running',
    succeeded: 'Succeeded',
    failed: 'Failed',
    interrupted: 'Interrupted',
  };
  const failures: Record<string, string> = {
    writerFenceRequired: 'The host needs a writer-fence check.',
    verificationDatabaseRequired: 'The host needs an isolated verification database.',
    generationUnavailable: 'The backup generation is unavailable on the host.',
    workerInterrupted: 'The host worker was interrupted. Review its logs before retrying.',
    hostToolFailed: 'The host tool failed. Review its logs before retrying.',
    hostToolUnavailable: 'The host tool could not be started.',
  };

  let { tenantId }: { tenantId: string } = $props();
  let jobs = $state<Job[] | null>(null);
  let loading = $state(false);
  let saving = $state(false);
  let message = $state('');
  let retry = $state<{ id: string; kind: Kind; generationId: string | null } | null>(null);
  const lifetime = new AbortController();
  onDestroy(() => lifetime.abort());

  async function load() {
    if (loading || !tenantId) return;
    loading = true;
    message = '';
    try {
      jobs = await fetchWithAuth<Job[]>(endpoint, { tenantId, signal: lifetime.signal });
    } catch (error) {
      if (lifetime.signal.aborted) return;
      jobs = null;
      if (error instanceof AccessDeniedError) {
        message = 'Server backup jobs require the configured installation operator.';
      } else if (error instanceof ApiRequestError && error.status === 404) {
        message = 'Server backup jobs are disabled for this installation.';
      } else {
        message = 'Could not load server backup jobs. Try refreshing.';
      }
    } finally {
      loading = false;
    }
  }

  async function queue(kind: Kind, generationId: string | null = null) {
    if (saving) return;
    saving = true;
    message = '';
    const request =
      retry?.kind === kind && retry.generationId === generationId
        ? retry
        : { id: crypto.randomUUID(), kind, generationId };
    retry = request;
    try {
      const job = await fetchWithAuth<Job>(endpoint, {
        tenantId,
        method: 'POST',
        body: request,
        signal: lifetime.signal,
      });
      jobs = [job, ...(jobs ?? []).filter((item) => item.id !== job.id)].slice(0, 100);
      retry = null;
      message = 'Request accepted.';
    } catch (error) {
      if (lifetime.signal.aborted) return;
      if (error instanceof AccessDeniedError) jobs = null;
      message =
        error instanceof ApiRequestError || error instanceof AccessDeniedError
          ? error.message
          : 'Could not confirm the request. Use the same action to retry.';
    } finally {
      saving = false;
    }
  }
</script>

<details
  class="shrink-0 border-b border-[var(--color-border)] px-4 py-3"
  ontoggle={(event) => {
    if (event.currentTarget.open && jobs === null) void load();
  }}
>
  <summary class="cursor-pointer text-sm font-semibold">Server backup and recovery</summary>
  <div class="mt-3 flex flex-col gap-3">
    <div class="flex flex-wrap gap-2">
      <Button size="sm" variant="secondary" onclick={load} disabled={loading || saving}>
        Refresh jobs
      </Button>
      {#if jobs}
        <Button
          size="sm"
          variant="primary"
          onclick={() => queue('backup')}
          disabled={saving || loading}
        >
          Queue backup
        </Button>
      {/if}
    </div>
    {#if message || loading}
      <p role="status" class="text-sm">{message || 'Loading backup jobs…'}</p>
    {/if}
    {#if jobs}
      <p class="text-sm text-[var(--color-text-secondary)]">
        The host operator fences writers before running a backup. Verification rehearses a restore
        in an isolated database.
      </p>
      {#if jobs.length === 0}
        <p class="text-sm">No server backup jobs yet.</p>
      {:else}
        <div class="max-h-64 overflow-auto">
          <Table label="Server backup jobs" class="text-left text-sm">
            {#snippet header()}
              <tr>
                <th scope="col">Job</th>
                <th scope="col">Generation</th>
                <th scope="col">Status</th>
                <th scope="col">Requested</th>
                <th scope="col">Action</th>
              </tr>
            {/snippet}
            {#each jobs as job (job.id)}
              <tr>
                <td>
                  {job.kind === 'backup' ? 'Backup' : 'Verification'}
                  <code class="block text-xs">{job.id}</code>
                </td>
                <td><code class="text-xs">{job.generationId}</code></td>
                <td>
                  {stateLabels[job.state]}
                  {#if job.failure}
                    <span class="block text-xs"
                      >{failures[job.failure] ?? 'Review the host logs.'}</span
                    >
                  {/if}
                </td>
                <td
                  ><time datetime={job.requestedAt}
                    >{new Date(job.requestedAt).toLocaleString('en-US')}</time
                  ></td
                >
                <td>
                  {#if job.kind === 'backup' && job.state === 'succeeded'}
                    <Button
                      size="sm"
                      variant="secondary"
                      onclick={() => queue('verify', job.generationId)}
                      disabled={saving || loading}
                    >
                      Verify backup
                    </Button>
                  {/if}
                </td>
              </tr>
            {/each}
          </Table>
        </div>
      {/if}
    {/if}
  </div>
</details>
