<!--
  ActivityIsometric
  The same days as ActivityHeatmap, drawn as columns seen from above and to the side: the
  taller and darker a column, the more items count on its day. The pointer reads the date and
  the number of the column under it. The months and the weekdays are named at the two front
  edges. Columns hide each other, so the picture can be seen from four sides (turn): a day
  behind a column on one side stands in front of it on the opposite one. A day is not opened
  here and is not read out one by one; the accessible name carries the summary instead, and
  the grid stays the way to open a day.

  Drawn as SVG without a library, so the colours follow the theme and a test can count columns.
-->
<script lang="ts">
  import {
    dayTip,
    isometricScene,
    layoutCalendar,
    type ActivityDay,
    type IsometricColumn,
    type IsometricOptions,
    type IsometricTurn,
  } from '../../utils/activity-calendar';

  interface Props {
    from: string;
    to: string;
    days: readonly ActivityDay[];
    today: string;
    /** Accessible name. Say what the summary statistics say. */
    label: string;
    options?: IsometricOptions;
    /** Where the picture is seen from. Sunday in front and the months on the right when left out. */
    turn?: IsometricTurn;
    class?: string;
  }

  let { from, to, days, today, label, options, turn = 0, class: className = '' }: Props = $props();

  const scene = $derived(
    isometricScene(layoutCalendar(from, to, days, today), { ...options, turn })
  );

  let root = $state<HTMLDivElement>();
  let tip = $state<{ text: string; x: number; y: number } | null>(null);

  // The browser gives the pointer to the face that is drawn on top, so a hidden column is never read.
  function showTip(event: Event, column: IsometricColumn) {
    if (!root) return;
    const group = event.currentTarget as SVGGElement;
    const box = (group.querySelector('.top') ?? group).getBoundingClientRect();
    const frame = root.getBoundingClientRect();
    tip = {
      text: dayTip(column),
      x: box.left + box.width / 2 - frame.left,
      y: box.top - frame.top,
    };
  }

  const hideTip = () => (tip = null);
</script>

<div class="activity-isometric {className}" bind:this={root}>
  <svg
    viewBox={scene.view.join(' ')}
    width={scene.view[2]}
    height={scene.view[3]}
    role="img"
    aria-label={label}
    data-turn={scene.turn}
  >
    {#each scene.columns as column (column.date)}
      <!-- Inside a picture every part is presentational; the role says so where the pointer is heard. -->
      <g
        role="presentation"
        class="column level-{column.level}"
        data-date={column.date}
        data-count={column.count}
        data-height={column.height}
        onpointerenter={(event) => showTip(event, column)}
        onpointerleave={hideTip}
      >
        {#if column.left}<polygon class="side left" points={column.left} />{/if}
        {#if column.right}<polygon class="side right" points={column.right} />{/if}
        <polygon class="top" points={column.top} />
      </g>
    {/each}
    <g class="names" font-size={scene.nameSize}>
      {#each scene.months as name (name.x)}
        <text class="month" x={name.x} y={name.y} text-anchor={name.anchor}>{name.text}</text>
      {/each}
      {#each scene.weekdays as name (name.text)}
        <text class="weekday" x={name.x} y={name.y} text-anchor={name.anchor}>{name.text}</text>
      {/each}
    </g>
  </svg>
  {#if tip}
    <div class="tip" style:left="{tip.x}px" style:top="{tip.y}px" aria-hidden="true">
      {tip.text}
    </div>
  {/if}
</div>

<style>
  .activity-isometric {
    position: relative;
    min-width: 0;
    max-width: 100%;
  }
  svg {
    display: block;
    max-width: 100%;
    height: auto;
  }
  .column {
    --face: var(--color-bg-tertiary);
  }
  .level-1 {
    --face: var(--color-heatmap-level-1);
  }
  .level-2 {
    --face: var(--color-heatmap-level-2);
  }
  .level-3 {
    --face: var(--color-heatmap-level-3);
  }
  .level-4 {
    --face: var(--color-heatmap-level-4);
  }
  /* One colour for a column; the sides are the same colour in shade. */
  .top {
    fill: var(--face);
    stroke: color-mix(in srgb, var(--color-text-primary) 14%, transparent);
    stroke-width: 0.5;
  }
  .left {
    fill: color-mix(in srgb, var(--face) 82%, black);
  }
  .right {
    fill: color-mix(in srgb, var(--face) 64%, black);
  }
  .column:hover .top {
    stroke: var(--color-text-primary);
    stroke-width: 1;
  }
  /* The colour of the names around the grid. They are not a day: the pointer passes through. */
  .names {
    fill: var(--color-text-tertiary);
    pointer-events: none;
    user-select: none;
  }
  /* The same tip as ActivityHeatmap shows on a day. */
  .tip {
    position: absolute;
    z-index: 10;
    transform: translate(-50%, calc(-100% - 6px));
    padding: var(--space-1) var(--space-2);
    border-radius: var(--radius-md, 6px);
    background: var(--color-neutral-800);
    color: var(--color-neutral-50);
    font-size: var(--text-xs);
    white-space: nowrap;
    pointer-events: none;
  }
  :global(.dark) .tip {
    background: var(--color-neutral-200);
    color: var(--color-neutral-900);
  }
</style>
