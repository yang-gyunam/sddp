<script lang="ts" generics="Props extends object">
  import type { Component, Snippet } from 'svelte';
  import type { LazyEditionComponent } from './registry';

  // Renders the edition's component when one is registered, otherwise the shared fallback.
  let {
    load,
    props,
    fallback,
  }: { load: LazyEditionComponent<Props> | undefined; props: Props; fallback?: Snippet } = $props();
</script>

{#if load}
  {#await load() then module}
    {@const Implementation = module.default as Component<Record<string, unknown>>}
    <Implementation {...props as Record<string, unknown>} />
  {/await}
{:else}
  {@render fallback?.()}
{/if}
