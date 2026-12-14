<!--
  ActivityHeatmap
  A year of days as a grid: one column for each week, one row for each weekday. Each day that
  has come is a link; the colour says how many items count on it. Draws one period at a time
  from the counts it is given, and knows nothing about where they come from.

  The grid is one stop in the Tab order. Arrow keys move between days, Home and End go to the
  first and last day, and Enter follows the link of the day in focus.
-->
<script lang="ts">
  import { tick } from 'svelte';
  import {
    WEEKDAYS,
    cellName,
    dateOf,
    dayNumber,
    dayTip,
    layoutCalendar,
    levelLabels,
    type ActivityDay,
    type CalendarCell,
  } from '../../utils/activity-calendar';

  interface Props {
    /** First and last day of the period, YYYY-MM-DD. */
    from: string;
    to: string;
    /** Days with items. A day that is missing has none. */
    days: readonly ActivityDay[];
    today: string;
    /** The address a day opens. */
    hrefFor: (date: string) => string;
    /** Called instead of following the link, unless the reader asked for a new window. */
    onopen?: (date: string) => void;
    /** Accessible name of the grid. */
    label?: string;
    class?: string;
  }

  let {
    from,
    to,
    days,
    today,
    hrefFor,
    onopen,
    label = 'Activity by day',
    class: className = '',
  }: Props = $props();

  const layout = $derived(layoutCalendar(from, to, days, today));
  const rows = $derived.by(() => {
    const grid: (CalendarCell | null)[][] = Array.from({ length: 7 }, () =>
      Array<CalendarCell | null>(layout.weeks).fill(null)
    );
    for (const cell of layout.cells) grid[cell.weekday]![cell.week] = cell;
    return grid;
  });
  const linked = $derived(layout.cells.filter((cell) => !cell.future));
  const firstDay = $derived(linked.length ? dayNumber(linked[0]!.date) : 0);
  const lastDay = $derived(linked.length ? dayNumber(linked[linked.length - 1]!.date) : -1);
  const legend = $derived(levelLabels(layout.thresholds, layout.max));

  let root = $state<HTMLDivElement>();
  let chosen = $state<string | null>(null);
  let tip = $state<{ text: string; x: number; y: number } | null>(null);
  // The one day in the Tab order: where the reader last was, else the most recent day.
  const active = $derived.by(() => {
    if (chosen && linked.length) {
      const day = dayNumber(chosen);
      if (day >= firstDay && day <= lastDay) return chosen;
    }
    return linked.length ? dateOf(lastDay) : null;
  });

  async function focusDay(day: number) {
    if (!linked.length) return;
    const date = dateOf(Math.min(lastDay, Math.max(firstDay, day)));
    chosen = date;
    await tick();
    root?.querySelector<HTMLElement>(`a[data-date="${date}"]`)?.focus();
  }

  function move(event: KeyboardEvent, cell: CalendarCell) {
    const day = dayNumber(cell.date);
    const steps: Record<string, number> = {
      ArrowLeft: day - 7,
      ArrowRight: day + 7,
      ArrowUp: day - 1,
      ArrowDown: day + 1,
      Home: firstDay,
      End: lastDay,
    };
    const target = steps[event.key];
    if (target === undefined || event.altKey || event.ctrlKey || event.metaKey) return;
    event.preventDefault();
    void focusDay(target);
  }

  function open(event: MouseEvent, cell: CalendarCell) {
    chosen = cell.date;
    if (
      !onopen ||
      event.button !== 0 ||
      event.metaKey ||
      event.ctrlKey ||
      event.shiftKey ||
      event.altKey
    )
      return;
    event.preventDefault();
    onopen(cell.date);
  }

  function showTip(event: Event, cell: CalendarCell) {
    if (!root) return;
    const box = (event.currentTarget as HTMLElement).getBoundingClientRect();
    const frame = root.getBoundingClientRect();
    tip = {
      text: dayTip(cell),
      x: box.left + box.width / 2 - frame.left,
      y: box.top - frame.top,
    };
  }

  const hideTip = () => (tip = null);
</script>

<div class="activity-heatmap {className}" bind:this={root} style:--weeks={layout.weeks}>
  <div class="scroller" onscroll={hideTip}>
    <div class="months" aria-hidden="true">
      {#each layout.months as month (month.week)}
        <span style:grid-column={month.week + 1}>{month.label}</span>
      {/each}
    </div>
    <div class="weekdays" aria-hidden="true">
      {#each WEEKDAYS as name, weekday (name)}
        <span style:grid-row={weekday + 1}>{weekday % 2 ? name : ''}</span>
      {/each}
    </div>
    <div class="days" role="grid" aria-label={label} aria-colcount={layout.weeks} aria-rowcount={7}>
      {#each rows as row, weekday (weekday)}
        <div class="week-row" role="row" aria-label={WEEKDAYS[weekday]}>
          {#each row as cell, week (week)}
            <div
              role="gridcell"
              class="slot"
              style:grid-column={week + 1}
              style:grid-row={weekday + 1}
            >
              {#if cell && !cell.future}
                <a
                  class="day level-{cell.level}"
                  href={hrefFor(cell.date)}
                  data-date={cell.date}
                  data-count={cell.count}
                  data-level={cell.level}
                  aria-label={cellName(cell)}
                  aria-current={cell.date === today ? 'date' : undefined}
                  tabindex={cell.date === active ? 0 : -1}
                  onclick={(event) => open(event, cell)}
                  onkeydown={(event) => move(event, cell)}
                  onfocus={(event) => {
                    chosen = cell.date;
                    showTip(event, cell);
                  }}
                  onblur={hideTip}
                  onpointerenter={(event) => showTip(event, cell)}
                  onpointerleave={hideTip}
                ></a>
              {:else if cell}
                <span class="day future" data-date={cell.date} data-future></span>
              {/if}
            </div>
          {/each}
        </div>
      {/each}
    </div>
  </div>
  <ul class="legend" aria-label="Colour levels">
    <li class="legend-end" aria-hidden="true">Less</li>
    <li title="No items" aria-label="No items"><span class="day level-0"></span></li>
    {#each legend as range, index (index)}
      {@const text = range
        ? `${range} ${range === '1' ? 'item' : 'items'}`
        : 'Not used in this period'}
      <li title={text} aria-label="Level {index + 1}: {text}">
        <span class="day level-{index + 1}"></span>
      </li>
    {/each}
    <li class="legend-end" aria-hidden="true">More</li>
  </ul>
  {#if tip}
    <div class="tip" style:left="{tip.x}px" style:top="{tip.y}px" aria-hidden="true">
      {tip.text}
    </div>
  {/if}
</div>

<style>
  .activity-heatmap {
    --cell: 11px;
    --gap: 3px;
    --edge: color-mix(in srgb, var(--color-text-primary) 12%, transparent);
    position: relative;
    /* As wide as its weeks, so the weekday names and the legend stay at the edges of the grid. */
    width: fit-content;
    max-width: 100%;
    min-width: 0;
    font-size: var(--text-xs);
    color: var(--color-text-tertiary);
  }
  /* High contrast: every day, empty or not, has an outline that stands against the page. */
  :global([data-contrast='high']) .activity-heatmap {
    --edge: color-mix(in srgb, var(--color-text-primary) 60%, transparent);
  }
  @media (prefers-contrast: more) {
    .activity-heatmap {
      --edge: color-mix(in srgb, var(--color-text-primary) 60%, transparent);
    }
  }
  /* A narrow panel scrolls the year sideways; the page around it does not move. */
  .scroller {
    display: grid;
    grid-template-columns: max-content max-content;
    grid-template-rows: auto auto;
    column-gap: var(--space-2);
    row-gap: var(--space-1);
    overflow-x: auto;
    padding: 2px 2px var(--space-2);
  }
  .months,
  .days {
    display: grid;
    grid-template-columns: repeat(var(--weeks), var(--cell));
    column-gap: var(--gap);
  }
  .months {
    grid-column: 2;
    height: 1.2em;
    line-height: 1.2;
  }
  .months span {
    white-space: nowrap;
  }
  .weekdays,
  .days {
    grid-row: 2;
    grid-template-rows: repeat(7, var(--cell));
    row-gap: var(--gap);
  }
  .weekdays {
    display: grid;
    grid-column: 1;
    line-height: var(--cell);
  }
  .week-row {
    display: contents;
  }
  .slot {
    width: var(--cell);
    height: var(--cell);
  }
  .day {
    display: block;
    width: var(--cell);
    height: var(--cell);
    border-radius: 2px;
    background: var(--color-bg-tertiary);
    /* An edge of the text colour keeps an empty day and a light level apart on any theme. */
    box-shadow: inset 0 0 0 1px var(--edge);
  }
  .level-1 {
    background: var(--color-heatmap-level-1);
  }
  .level-2 {
    background: var(--color-heatmap-level-2);
  }
  .level-3 {
    background: var(--color-heatmap-level-3);
  }
  .level-4 {
    background: var(--color-heatmap-level-4);
  }
  .future {
    background: transparent;
    box-shadow: none;
  }
  a.day:hover {
    box-shadow: inset 0 0 0 1px var(--color-text-secondary);
  }
  a.day:focus-visible {
    outline: 2px solid var(--color-focus-ring);
    outline-offset: 1px;
  }
  .legend {
    display: flex;
    align-items: center;
    justify-content: flex-end;
    gap: var(--gap);
    margin: 0;
    padding: 0;
    list-style: none;
  }
  .legend-end {
    padding: 0 var(--space-1);
  }
  .tip {
    position: absolute;
    z-index: 10;
    transform: translate(-50%, calc(-100% - 6px));
    padding: var(--space-1) var(--space-2);
    border-radius: var(--radius-md, 6px);
    background: var(--color-neutral-800);
    color: var(--color-neutral-50);
    white-space: nowrap;
    pointer-events: none;
  }
  /* The Tooltip control turns light on a dark theme; this follows it. */
  :global(.dark) .tip {
    background: var(--color-neutral-200);
    color: var(--color-neutral-900);
  }
</style>
