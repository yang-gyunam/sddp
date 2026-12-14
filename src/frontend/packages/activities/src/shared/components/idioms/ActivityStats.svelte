<!--
  ActivityStats
  The summary of an activity calendar: the sum of the daily counts, the busiest day, the
  longest streak and the current streak. The numbers arrive calculated; this only words them.
  A card with nothing to show is left out: no busiest day or streak in an empty period, and no
  current streak for a period that does not contain today.
-->
<script lang="ts">
  import { CardGrid } from '@sddp/ui';
  import StatCard from './StatCard.svelte';
  import {
    dayCount,
    formatActivityDate,
    formatActivityRange,
    type ActivityStats,
  } from '../../utils/activity-calendar';

  interface Props {
    stats: ActivityStats;
    class?: string;
  }

  let { stats, class: className = '' }: Props = $props();
</script>

<CardGrid cols={4} gap="md" class={className}>
  <!-- An item that counts on two days is in the sum twice, so this is not "items". -->
  <StatCard
    title="Sum of daily counts"
    value={stats.total}
    subtitle={formatActivityRange(stats.from, stats.to)}
  />
  {#if stats.busiest}
    <StatCard
      title="Busiest day"
      value={stats.busiest.count}
      subtitle={formatActivityDate(stats.busiest.date)}
    />
  {/if}
  {#if stats.longest}
    <StatCard
      title="Longest streak"
      value={dayCount(stats.longest.days)}
      subtitle={formatActivityRange(stats.longest.from, stats.longest.to)}
    />
  {/if}
  {#if stats.current}
    <StatCard
      title="Current streak"
      value={dayCount(stats.current.days)}
      subtitle={stats.current.from && stats.current.to
        ? formatActivityRange(stats.current.from, stats.current.to)
        : 'No items today or yesterday'}
    />
  {/if}
</CardGrid>
