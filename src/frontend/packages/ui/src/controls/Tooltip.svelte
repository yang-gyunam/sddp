<script lang="ts">
  import { onDestroy } from 'svelte';
  import type { TooltipPlacement } from '../types';

  interface Props {
    content: string;
    placement?: TooltipPlacement;
    delay?: number;
    disabled?: boolean;
    focusable?: boolean;
    boundary?: HTMLElement;
    children?: import('svelte').Snippet;
    class?: string;
  }

  let {
    content,
    placement = 'top',
    delay = 200,
    disabled = false,
    focusable = false,
    boundary,
    children,
    class: className = '',
  }: Props = $props();

  let visible = $state(false);
  let timeoutId: ReturnType<typeof setTimeout> | null = null;
  let hovered = false;
  let focused = false;
  const descriptionId = $props.id();

  const placementClasses: Record<TooltipPlacement, { position: string; arrow: string }> = {
    top: {
      position: 'bottom-full left-1/2 -translate-x-1/2 mb-2',
      arrow:
        'top-full left-1/2 -translate-x-1/2 border-t-[var(--tooltip-background)] border-x-transparent border-b-transparent',
    },
    bottom: {
      position: 'top-full left-1/2 -translate-x-1/2 mt-2',
      arrow:
        'bottom-full left-1/2 -translate-x-1/2 border-b-[var(--tooltip-background)] border-x-transparent border-t-transparent',
    },
    left: {
      position: 'right-full top-1/2 -translate-y-1/2 mr-2',
      arrow:
        'left-full top-1/2 -translate-y-1/2 border-l-[var(--tooltip-background)] border-y-transparent border-r-transparent',
    },
    right: {
      position: 'left-full top-1/2 -translate-y-1/2 ml-2',
      arrow:
        'right-full top-1/2 -translate-y-1/2 border-r-[var(--tooltip-background)] border-y-transparent border-l-transparent',
    },
  };

  function showTooltip() {
    if (disabled || !content || visible || timeoutId !== null) return;
    timeoutId = setTimeout(() => {
      timeoutId = null;
      visible = true;
    }, delay);
  }

  function hideTooltip() {
    if (timeoutId) {
      clearTimeout(timeoutId);
      timeoutId = null;
    }
    visible = false;
  }

  function manageTooltip(element: HTMLElement) {
    function dismissOnEscape(event: KeyboardEvent) {
      if (event.key === 'Escape') hideTooltip();
    }

    const scrollBoundary = boundary;
    function adjustPosition() {
      if (!scrollBoundary) return;

      const inset = 4;
      const availableWidth = Math.max(0, scrollBoundary.clientWidth - 2 * inset);
      element.style.setProperty('--tooltip-max-width', `${availableWidth}px`);
      element.style.marginLeft = '';
      const viewport = scrollBoundary.getBoundingClientRect();
      const box = element.getBoundingClientRect();
      const minShift = viewport.left + inset - box.left;
      const maxShift = viewport.left + inset + availableWidth - box.right;
      const shift = Math.min(Math.max(0, minShift), maxShift);
      element.style.marginLeft = `${shift}px`;
      element.style.setProperty('--tooltip-shift', `${shift}px`);
    }

    adjustPosition();
    scrollBoundary?.addEventListener('scroll', adjustPosition);
    window.addEventListener('resize', adjustPosition);
    window.addEventListener('keydown', dismissOnEscape);
    return {
      destroy() {
        scrollBoundary?.removeEventListener('scroll', adjustPosition);
        window.removeEventListener('resize', adjustPosition);
        window.removeEventListener('keydown', dismissOnEscape);
      },
    };
  }

  onDestroy(hideTooltip);
</script>

<!-- svelte-ignore a11y_no_noninteractive_tabindex (Static triggers can expose their tooltip on focus.) -->
<div
  role={focusable ? undefined : 'presentation'}
  class="relative inline-flex {className}"
  tabindex={focusable && !disabled ? 0 : undefined}
  aria-describedby={focusable && !disabled ? descriptionId : undefined}
  onmouseenter={() => {
    hovered = true;
    showTooltip();
  }}
  onmouseleave={() => {
    hovered = false;
    if (!focused) hideTooltip();
  }}
  onfocusin={() => {
    focused = true;
    showTooltip();
  }}
  onfocusout={(event) => {
    if (event.relatedTarget instanceof Node && event.currentTarget.contains(event.relatedTarget)) return;
    focused = false;
    if (!hovered) hideTooltip();
  }}
>
  {#if children}
    {@render children()}
  {/if}

  {#if focusable}
    <span id={descriptionId} class="sr-only">{content}</span>
  {/if}

  {#if visible && content}
    <div
      use:manageTooltip
      role="tooltip"
      class="tooltip absolute z-50 {placementClasses[placement].position} pointer-events-none"
      class:bounded-tooltip={boundary}
    >
      <div
        class="tooltip-content px-2 py-1 text-xs font-medium rounded shadow-lg whitespace-nowrap"
      >
        {content}
      </div>
      <div
        class="absolute w-0 h-0 border-4 {placementClasses[placement].arrow}"
        class:shifted-arrow={boundary && (placement === 'top' || placement === 'bottom')}
      ></div>
    </div>
  {/if}
</div>

<style>
  .tooltip {
    --tooltip-background: var(--color-neutral-800);
    --tooltip-text: white;
  }

  :global(.dark) .tooltip {
    --tooltip-background: var(--color-neutral-200);
    --tooltip-text: var(--color-neutral-900);
  }

  .tooltip-content {
    background-color: var(--tooltip-background);
    color: var(--tooltip-text);
  }

  .bounded-tooltip {
    inline-size: max-content;
    max-inline-size: var(--tooltip-max-width);
  }

  .bounded-tooltip .tooltip-content {
    white-space: normal;
    overflow-wrap: anywhere;
  }

  .shifted-arrow {
    left: clamp(0.5rem, calc(50% - var(--tooltip-shift, 0px)), calc(100% - 0.5rem));
  }
</style>
