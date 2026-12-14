<!--
  ProjectActivitySection
  The activity calendar of a project: how many items count on each day of a period, with a
  summary. A day opens Project Search for that day, so the calendar shows the numbers and the
  search shows what they are. Both read one source, so a day's number is the number of
  results its search returns for the same reader.

  One request for each period. The days are divided in the browser's time zone.
-->
<script lang="ts">
  import { onDestroy, untrack } from 'svelte';
  import { Button, Icon, Select, Spinner, Tooltip } from '@sddp/ui';
  import { RouterService, getTabState, updateTabState } from '@sddp/shell';
  import { authStore } from '@sddp/shell/auth/stores';
  import {
    ActivityHeatmap,
    ActivityIsometric,
    ActivityStats,
  } from '../../../shared/components/idioms';
  import {
    LAST_12_MONTHS,
    browserTimeZone,
    describeStats,
    nextTurn,
    periodOptions,
    periodRange,
    plausiblePeriod,
    plausibleTurn,
    resolvePeriod,
    summarize,
    todayIn,
    type IsometricTurn,
  } from '../../../shared/utils/activity-calendar';
  import { readProjectActivityCalendar } from '../../services/ProjectSearchService';
  import type { ProjectActivityDay } from '../../types';

  interface Props {
    projectId: string;
    /** The tab that remembers the chosen period and view. */
    tabId?: string;
    class?: string;
  }

  let { projectId, tabId = '', class: className = '' }: Props = $props();

  /** The narrowest panel that still shows a year of columns legibly. */
  const MIN_3D_WIDTH = 560;
  /** Once shown, the picture stays until the panel is this much narrower: its own height can bring a scrollbar. */
  const WIDTH_SLACK = 24;
  /** Larger than the idiom's default: the picture stands alone in the panel. */
  const PICTURE = { tile: 20, maxHeight: 80 };
  type Saved = { owner: string; period: string; view: '2d' | '3d'; turn?: IsometricTurn };
  type Shown = {
    period: string;
    from: string;
    to: string;
    today: string;
    days: ProjectActivityDay[];
  };

  const instance = $props.id();
  const zone = browserTimeZone();
  const tenant = $derived($authStore.user?.tenantId || '');
  const key = $derived(tabId || `project-${projectId}-dashboard`);
  const owner = $derived(JSON.stringify([tenant, projectId]));

  let period = $state(LAST_12_MONTHS);
  let threeD = $state(false);
  /** Where the picture is seen from. */
  let turn = $state<IsometricTurn>(0);
  let startYear = $state<number | null>(null);
  let today = $state(todayIn(zone));
  let shown = $state<Shown | null>(null);
  let loading = $state(false);
  let error = $state('');
  let fits3d = $state(false);
  let panel = $state<HTMLElement>();
  let restored = '';
  let generation = 0;
  let controller: AbortController | undefined;

  // Until the first answer names the start year, a remembered year stays a choice.
  const options = $derived(
    periodOptions(today, startYear ?? Number(/^\d{4}$/.test(period) ? period : today.slice(0, 4)))
  );
  const stats = $derived(shown ? summarize(shown.from, shown.to, shown.days, shown.today) : null);
  /** One view at a time: the picture when it is chosen and fits, else the grid. */
  const pictured = $derived(threeD && fits3d);

  function persist() {
    updateTabState<{ activity: Saved }>(key, {
      activity: { owner, period, view: threeD ? '3d' : '2d', turn },
    });
  }

  async function load(next: string) {
    const pid = projectId;
    const tid = tenant;
    if (!pid || !tid) return;
    const mine = ++generation;
    controller?.abort();
    const request = (controller = new AbortController());
    const now = todayIn(zone);
    const range = periodRange(next, now);
    loading = true;
    error = '';
    try {
      const result = await readProjectActivityCalendar(pid, tid, range, zone, request.signal);
      // A later period, or another project, owns the view now.
      if (mine !== generation || pid !== projectId) return;
      today = now;
      startYear = result.startYear;
      if (resolvePeriod(next, periodOptions(now, result.startYear)) !== next) {
        // A remembered year that is not a choice any more.
        period = LAST_12_MONTHS;
        persist();
        await load(LAST_12_MONTHS);
        return;
      }
      shown = { period: next, ...range, today: now, days: result.days };
    } catch (cause) {
      if (mine !== generation || pid !== projectId) return;
      error = cause instanceof Error ? cause.message : 'The project activity could not be read.';
    } finally {
      if (mine === generation) loading = false;
    }
  }

  $effect(() => {
    const identity = JSON.stringify([owner, key]);
    untrack(() => {
      if (restored === identity) return;
      const saved = getTabState<{ activity?: Saved }>(key)?.activity;
      const mine = saved?.owner === owner ? saved : undefined;
      period = plausiblePeriod(mine?.period, todayIn(zone));
      threeD = mine?.view === '3d';
      turn = plausibleTurn(mine?.turn);
      startYear = null;
      shown = null;
      restored = identity;
      void load(period);
    });
  });

  // The picture changes the height of the panel that is being measured. Applied while the observer
  // reports, that is a "ResizeObserver loop" error, which the app shell shows in place of the page.
  // So the width is applied in a frame of its own.
  $effect(() => {
    const element = panel;
    if (!element) return;
    const measure = () => {
      const width = element.clientWidth;
      fits3d = width >= (untrack(() => fits3d) ? MIN_3D_WIDTH - WIDTH_SLACK : MIN_3D_WIDTH);
    };
    let frame = 0;
    const observer = new ResizeObserver(() => {
      cancelAnimationFrame(frame);
      frame = requestAnimationFrame(measure);
    });
    observer.observe(element);
    measure();
    return () => {
      cancelAnimationFrame(frame);
      observer.disconnect();
    };
  });

  onDestroy(() => {
    generation++;
    controller?.abort();
  });

  function changePeriod(value: string) {
    if (value === period) return;
    period = value;
    persist();
    void load(value);
  }

  function toggleView() {
    threeD = !threeD;
    persist();
  }

  /** A quarter turn: the days behind a column come to the front two turns away. */
  function turnPicture() {
    turn = nextTurn(turn);
    persist();
  }

  const hrefFor = (date: string) =>
    `/project/${encodeURIComponent(projectId)}/search?activityDate=${date}`;
</script>

<section
  class="project-activity {className}"
  aria-labelledby="{instance}-title"
  aria-busy={loading}
  bind:this={panel}
>
  <div class="head">
    <h3 id="{instance}-title">Project activity</h3>
    <Tooltip
      focusable
      placement="bottom"
      content="Items count on the day they were created, and tasks also on the day they were completed. A streak that crosses the start or end of the period is cut there."
      boundary={panel}
    >
      <Icon
        name="info"
        size="sm"
        title="About project activity"
        class="text-[var(--color-text-tertiary)]"
      />
    </Tooltip>
    <div class="controls">
      {#if loading && shown}<Spinner size="sm" />{/if}
      <label for="{instance}-period" class="sr-only">Period</label>
      <Select
        id="{instance}-period"
        size="sm"
        placeholder=""
        value={period}
        {options}
        onchange={changePeriod}
        class="period"
      />
      <!--
        Beside the button that changes the view: the two act on the picture. That button stays
        last, so it does not move from under the pointer that pressed it.
      -->
      {#if pictured}
        <Button
          variant="outline"
          size="sm"
          title="Turn the picture to see the days behind a column"
          onclick={turnPicture}
        >
          Turn
        </Button>
      {/if}
      <!-- The name is the view a press shows, so the button carries no pressed state. -->
      <Button
        variant="outline"
        size="sm"
        disabled={!fits3d}
        title={!fits3d
          ? 'This panel is too narrow for the 3D view'
          : pictured
            ? 'Show the days as a grid'
            : 'Show the days as columns'}
        onclick={toggleView}
      >
        {pictured ? '2D view' : '3D view'}
      </Button>
    </div>
  </div>

  {#if error}
    <div class="notice" role="alert">
      <Icon name="alert-circle" size="sm" />
      <span>{error}</span>
      <Button variant="outline" size="sm" onclick={() => load(period)}>Retry</Button>
    </div>
  {:else if shown && stats}
    <ActivityStats {stats} />
    <!-- Either view stands in the same place, at the left edge of the panel. -->
    {#if pictured}
      <ActivityIsometric
        from={shown.from}
        to={shown.to}
        days={shown.days}
        today={shown.today}
        label="Project activity in 3D. {describeStats(stats)}"
        options={PICTURE}
        {turn}
      />
    {:else}
      <ActivityHeatmap
        from={shown.from}
        to={shown.to}
        days={shown.days}
        today={shown.today}
        label="Project activity by day"
        {hrefFor}
        onopen={(date) => RouterService.navigate(hrefFor(date))}
      />
    {/if}
  {:else}
    <div class="notice" role="status">
      <Spinner size="sm" /><span class="sr-only">Loading project activity</span>
    </div>
  {/if}
</section>

<style>
  .project-activity {
    display: flex;
    flex-direction: column;
    gap: var(--space-3);
    min-width: 0;
  }
  .head,
  .controls,
  .notice {
    display: flex;
    align-items: center;
    gap: var(--space-2);
  }
  .head h3 {
    font-size: var(--text-sm);
    font-weight: 600;
    color: var(--color-text-secondary);
  }
  .controls {
    margin-left: auto;
  }
  .controls :global(.period) {
    width: 10rem;
  }
  .notice {
    min-height: 6rem;
    justify-content: center;
    font-size: var(--text-sm);
    color: var(--color-text-secondary);
  }
</style>
