<script lang="ts">
  import { Button, Icon } from '@sddp/ui';

  let { open, onclick }: { open: boolean; onclick: (event: MouseEvent) => void } = $props();
</script>

<Button
  variant="unstyled"
  title="AI Chat"
  aria-label="AI Chat"
  aria-pressed={open}
  {onclick}
  class="inline-flex items-center justify-center h-6 w-6 rounded cursor-pointer focus-visible:outline-2 outline-[var(--color-accent-primary)] {open
    ? 'bg-[var(--color-accent-primary)]/10 text-[var(--color-accent-text)]'
    : 'text-[var(--color-text-tertiary)] hover:bg-[var(--color-bg-tertiary)]'}"
>
  <Icon name="sparkles" size="sm" />
</Button>
