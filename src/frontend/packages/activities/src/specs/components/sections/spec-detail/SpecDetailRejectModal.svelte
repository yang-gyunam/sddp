<script lang="ts">
  import { Button, Select, Textarea } from '@sddp/ui';
  import { Modal } from '@sddp/shell';
  import {
    SPEC_REJECTION_LABELS,
    type RejectRequest,
    type SpecRejectionCategory,
  } from '../../../types';

  let {
    onCancel,
    onSubmit,
  }: {
    onCancel: () => void;
    onSubmit: (request: RejectRequest) => Promise<boolean>;
  } = $props();

  const options = Object.entries(SPEC_REJECTION_LABELS).map(([value, label]) => ({ value, label }));
  let category = $state<SpecRejectionCategory | ''>('');
  let reason = $state('');
  let pending = $state(false);

  function close() {
    if (!pending) onCancel();
  }

  async function reject() {
    if (!category || !reason.trim() || pending) return;
    pending = true;
    try {
      if (await onSubmit({ category, reason: reason.trim() })) onCancel();
    } finally {
      pending = false;
    }
  }
</script>

<Modal open title="Reject Spec" size="md" onClose={close}>
  <div class="space-y-4">
    <Select
      label="Rejection category"
      {options}
      placeholder="Choose a category"
      bind:value={category}
      disabled={pending}
    />
    {#if category}
      <p class="text-sm text-[var(--color-text-secondary)]">
        {category === 'criteria-change'
          ? 'Revise the acceptance criteria before requesting review again.'
          : 'Bring the implementation into line with the current acceptance criteria and update its evidence.'}
      </p>
    {/if}
    <Textarea
      label="Reason"
      required
      maxLength={2000}
      rows={3}
      bind:value={reason}
      disabled={pending}
    />
  </div>

  {#snippet footer()}
    <div class="flex justify-end gap-2">
      <Button variant="ghost" disabled={pending} onclick={close}>Cancel</Button>
      <Button variant="danger" disabled={!category || !reason.trim() || pending} onclick={reject}>
        {pending ? 'Rejecting…' : 'Reject'}
      </Button>
    </div>
  {/snippet}
</Modal>
