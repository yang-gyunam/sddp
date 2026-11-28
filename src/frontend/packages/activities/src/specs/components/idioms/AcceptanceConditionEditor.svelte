<script lang="ts">
  import { Button, Input, Select } from '@sddp/ui';
  import type { SpecAcceptanceCondition } from '../../types';

  let {
    conditions = $bindable([]),
    markdown,
    source,
  }: {
    conditions?: SpecAcceptanceCondition[];
    markdown: string;
    source?: HTMLTextAreaElement;
  } = $props();

  const ruleOptions = [
    { value: 'accessibility-equals', label: 'Accessibility' },
    { value: 'method-return-type-equals', label: 'Return type' },
  ];
  const accessibilityOptions = [
    'Public',
    'Private',
    'Protected',
    'Internal',
    'ProtectedOrInternal',
    'ProtectedAndInternal',
    'NotApplicable',
  ].map((value) => ({ value, label: value }));

  let selectionError = $state('');

  function markdownOffset(textareaOffset: number): number {
    // The textarea normalizes CRLF to LF, while code bindings use offsets in the saved Markdown.
    let offset = textareaOffset;
    for (const newline of markdown.matchAll(/\r\n/g)) {
      if (newline.index >= offset) break;
      offset++;
    }
    return offset;
  }

  function selectQuote(existing?: SpecAcceptanceCondition) {
    if (!source) return;
    const start = markdownOffset(source.selectionStart);
    const quote = markdown.slice(start, markdownOffset(source.selectionEnd));
    if (!quote.trim() || quote.length > 2048) {
      selectionError = 'Select 1 to 2,048 characters from Acceptance Criteria.';
      return;
    }
    selectionError = '';
    if (existing) {
      existing.start = start;
      existing.quote = quote;
      return;
    }
    conditions = [
      ...conditions,
      {
        id: crypto.randomUUID(),
        start,
        quote,
        ruleId: 'accessibility-equals',
        expected: 'Public',
        declarationIdentity: '',
      },
    ];
  }
</script>

<div class="space-y-3">
  <Button
    size="sm"
    variant="secondary"
    disabled={conditions.length >= 30}
    onclick={() => selectQuote()}
  >
    Add condition from selection
  </Button>
  {#if selectionError}<p role="alert">{selectionError}</p>{/if}
  {#each conditions as condition (condition.id)}
    <fieldset class="space-y-2 rounded border border-[var(--color-border-secondary)] p-3">
      <legend class="text-sm">Acceptance condition</legend>
      <blockquote class="whitespace-pre-wrap wrap-anywhere text-sm">{condition.quote}</blockquote>
      {#if markdown.slice(condition.start, condition.start + condition.quote.length) !== condition.quote}
        <p role="alert">Select the updated text to replace this quote.</p>
      {/if}
      <Input
        label="Declaration identity"
        bind:value={condition.declarationIdentity}
        maxlength={4096}
      />
      <Select
        label="Rule"
        options={ruleOptions}
        bind:value={condition.ruleId}
        onchange={(rule) => (condition.expected = rule === 'accessibility-equals' ? 'Public' : '')}
      />
      {#if condition.ruleId === 'accessibility-equals'}
        <Select
          label="Expected accessibility"
          options={accessibilityOptions}
          bind:value={condition.expected}
        />
      {:else}
        <Input
          label="Expected return type ID"
          placeholder="t:…"
          bind:value={condition.expected}
          maxlength={66}
        />
      {/if}
      {#if condition.test}
        <Input label="Registered test target" bind:value={condition.test.target} maxlength={80} />
        <Input
          label="Test class and method"
          placeholder="Example.Tests.Check"
          bind:value={condition.test.name}
          maxlength={512}
        />
      {/if}
      <div class="flex flex-wrap gap-2">
        <Button
          size="sm"
          variant="secondary"
          onclick={() => (condition.test = condition.test ? null : { target: '', name: '' })}
        >
          {condition.test ? 'Remove linked test' : 'Link registered test'}
        </Button>
        <Button size="sm" variant="secondary" onclick={() => selectQuote(condition)}
          >Replace quote from selection</Button
        >
        <Button
          size="sm"
          variant="ghost"
          onclick={() => (conditions = conditions.filter((item) => item.id !== condition.id))}
          >Remove condition</Button
        >
      </div>
    </fieldset>
  {/each}
</div>
