<!--
  MemberCard Component
  Row-style display of a project member's effort summary (grid layout)
-->
<script lang="ts">
  import { Button, RadialProgress } from '@sddp/ui';
  import { formatPercent, Avatar } from '@sddp/shell';
  import type { MemberEffortSummary } from '../../types';
  import { formatHours, getUtilizationGrade } from '../../stores';

  interface Props {
    member: MemberEffortSummary;
    isSelected?: boolean;
    onclick?: () => void;
    class?: string;
  }

  let { member, isSelected = false, onclick, class: className = '' }: Props = $props();

  // Calculated values
  const remaining = $derived(member.totalAllocated - member.totalSpent);
  const utilizationVariant = $derived(getUtilizationGrade(member.utilizationRate).variant);
  const utilizationLabel = $derived(
    formatPercent(Math.round(member.utilizationRate) / 100, { maximumFractionDigits: 0 })
  );
</script>

{#snippet producedItem(label: string, count: number)}
  <span class="member-card__meta-item" title={`${label} ${count}`}>
    <span>{label}</span>
    <span class="member-card__meta-count">{count}</span>
  </span>
{/snippet}

<Button
  variant="unstyled"
  class="member-card {isSelected ? 'member-card--selected' : ''} {className}"
  {onclick}
>
  <!-- Member Info -->
  <div class="member-card__member">
    <div class="member-card__avatar">
      <Avatar name={member.userName} avatarUrl={member.avatarUrl} size="sm" />
    </div>
    <div class="member-card__member-info">
      <span class="member-card__name">{member.userName}</span>
      <div class="member-card__meta" aria-label="Produced items">
        {@render producedItem('Req', member.requirementsCreated)}
        {@render producedItem('Specs', member.specsCreated)}
        {@render producedItem('Gloss', member.glossaryTermsCreated)}
        {@render producedItem('Art', member.artifactsCreated)}
      </div>
    </div>
  </div>

  <!-- Allocated -->
  <span class="member-card__num">{formatHours(member.totalAllocated)}</span>

  <!-- Spent -->
  <span class="member-card__num">{formatHours(member.totalSpent)}</span>

  <!-- Remaining -->
  <span
    class="member-card__num member-card__num--remaining"
    class:member-card__num--negative={remaining < 0}
  >
    {formatHours(remaining)}
  </span>

  <!-- Progress -->
  <div class="member-card__progress" title={utilizationLabel}>
    <RadialProgress value={member.utilizationRate} size="xs" variant={utilizationVariant} />
  </div>
</Button>

<style>
  :global(.member-card) {
    display: grid;
    grid-template-columns: 1fr 68px 52px 72px 48px;
    gap: 4px;
    align-items: center;
    width: 100%;
    padding: 0.5rem 0.75rem;
    background-color: transparent;
    border: none;
    border-bottom: 1px solid var(--color-border);
    cursor: pointer;
    transition: background-color 150ms ease;
    text-align: left;
  }

  :global(.member-card:hover) {
    background-color: var(--color-bg-tertiary);
  }

  :global(.member-card--selected) {
    background-color: color-mix(in srgb, var(--color-accent-primary) 10%, transparent);
  }

  :global(.member-card--selected:hover) {
    background-color: color-mix(in srgb, var(--color-accent-primary) 15%, transparent);
  }

  /* Member Info */
  .member-card__member {
    display: flex;
    align-items: center;
    gap: 0.5rem;
    min-width: 0;
  }

  .member-card__avatar {
    flex-shrink: 0;
    width: 28px;
    height: 28px;
    border-radius: 50%;
    overflow: hidden;
    background-color: var(--color-bg-tertiary);
  }

  :global(.member-card__avatar-text) {
    display: flex;
    align-items: center;
    justify-content: center;
    width: 100%;
    height: 100%;
    font-size: 11px;
    font-weight: 600;
    color: white;
    /* background color set dynamically via Tailwind class */
  }

  .member-card__name {
    font-size: var(--text-sm);
    font-weight: 500;
    color: var(--color-text-primary);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .member-card__member-info {
    display: flex;
    flex-direction: column;
    gap: 0.15rem;
    min-width: 0;
  }

  .member-card__meta {
    display: grid;
    grid-template-columns: repeat(2, max-content minmax(0, max-content));
    gap: 0.125rem 0.1875rem;
    font-size: var(--text-2xs, 0.65rem);
    color: var(--color-text-tertiary);
  }

  .member-card__meta-item {
    display: grid;
    grid-column: span 2;
    grid-template-columns: subgrid;
  }

  .member-card__meta-item > span {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .member-card__meta-count {
    font-variant-numeric: tabular-nums;
  }

  .member-card__meta-item:nth-child(odd) .member-card__meta-count {
    margin-inline-end: 0.375rem;
  }

  /* Numeric Values */
  .member-card__num {
    font-size: var(--text-xs);
    font-weight: 500;
    color: var(--color-text-secondary);
    text-align: center;
    font-variant-numeric: tabular-nums;
  }

  .member-card__num--negative {
    color: var(--color-danger-500);
  }

  /* Progress */
  .member-card__progress {
    display: flex;
    justify-content: center;
  }
</style>
