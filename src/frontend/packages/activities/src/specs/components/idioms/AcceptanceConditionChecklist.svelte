<script lang="ts">
  import type {
    SpecAcceptanceCondition,
    SpecConditionObservation,
    SpecConditionTestObservation,
  } from '../../types';

  let {
    conditions = [],
    observations = [],
    tests = [],
  }: {
    conditions?: SpecAcceptanceCondition[];
    observations?: SpecConditionObservation[];
    tests?: SpecConditionTestObservation[];
  } = $props();

  const testLabels: Record<string, string> = {
    passed: 'Passed',
    failed: 'Failed',
    skipped: 'Skipped',
    interrupted: 'Interrupted',
    queued: 'Queued',
    running: 'Running',
    historical: 'Earlier run',
    unavailable: 'Case result unavailable',
    'not-run': 'Not run',
  };

  function result(code?: string, test?: string) {
    if (code === 'violated' || test === 'failed') return 'Violated';
    if (code === 'satisfied' && (test === undefined || test === 'passed')) return 'Satisfied';
    return 'Unverified';
  }
</script>

{#if conditions.length}
  <section aria-label="Acceptance condition checklist" class="space-y-2">
    <h4 class="font-medium">Acceptance conditions</h4>
    <ul class="space-y-2">
      {#each conditions as condition (condition.id)}
        {@const observation = observations.find((item) => item.conditionId === condition.id)}
        {@const test = condition.test
          ? (tests.find((item) => item.conditionId === condition.id)?.status ?? 'not-run')
          : undefined}
        <li class="space-y-1 text-sm">
          <div class="flex flex-wrap items-baseline gap-x-2">
            <blockquote class="whitespace-pre-wrap wrap-anywhere">{condition.quote}</blockquote>
            <strong>{result(observation?.status, test)}</strong>
          </div>
          <p class="wrap-anywhere">
            {condition.ruleId === 'accessibility-equals' ? 'Accessibility' : 'Return type'}
            · Expected <code>{condition.expected}</code>
          </p>
          {#if condition.test && test}
            <p class="wrap-anywhere">
              Test <code>{condition.test.name}</code> · {testLabels[test] ?? testLabels.unavailable}
            </p>
          {/if}
          <details class="text-[var(--color-text-secondary)]">
            <summary>Binding details</summary>
            <p class="wrap-anywhere">Declaration <code>{condition.declarationIdentity}</code></p>
            <p>Acceptance Criteria · Offset {condition.start} · Length {condition.quote.length}</p>
          </details>
          {#if observation}
            <details class="text-[var(--color-text-secondary)]">
              <summary>Observation details</summary>
              <p class="wrap-anywhere">
                {observation.observed ? `Observed ${observation.observed}` : observation.reason}
              </p>
              {#each observation.locations as location (location.documentPath + ':' + location.span.start)}
                <p class="wrap-anywhere">{location.documentPath} · Offset {location.span.start}</p>
              {/each}
            </details>
          {/if}
        </li>
      {/each}
    </ul>
  </section>
{/if}
