<!--
  DocView — renders Doc blocks as fixed A4 pages. Fonts load first, then blocks are measured in
  an offscreen page and split into pages once; the screen and the printout use the same pages.
  The active DocView copies its pages into the print-only root for the duration of printing.
-->
<script lang="ts">
  import { onDestroy, onMount, tick, untrack } from 'svelte';
  import { Button, Spinner } from '@sddp/ui';
  import { RouterService } from '@sddp/shell';
  import { paginate, type DocMeasure, type DocPageSlot } from './doc-paginate';
  import { DOC_PRINT_ROOT_ID, ensureDocStyles, loadDocFonts } from './doc-styles';
  import type { DocContent, DocTocItem } from './doc-types';

  interface Props {
    /** Builds fresh blocks; called on every layout. */
    content: () => DocContent;
    /** Changing this rebuilds the pages. */
    buildKey: string;
    headerLeft: string;
    headerRight: string;
    footerLeft: string;
    /** Screen-only notice above the pages (never printed). */
    banner?: string | null;
    tabId?: string;
  }

  let {
    content,
    buildKey,
    headerLeft,
    headerRight,
    footerLeft,
    banner = null,
    tabId,
  }: Props = $props();

  const PAGE_WIDTH_PX = (210 * 96) / 25.4;
  const ZOOMS = [0.5, 0.67, 0.8, 1, 1.25, 1.5];

  let status = $state<'loading' | 'ready' | 'error'>('loading');
  let errorText = $state('');
  let pageCount = $state(0);
  let zoom = $state(1);
  let tocOpen = $state(true);
  let toc = $state<DocTocItem[]>([]);
  /** Page number of each contents entry, read from the laid-out pages. */
  let tocPages = $state<Record<string, number>>({});
  let activeId = $state('');
  let root = $state<HTMLElement>();
  // The page host has no Svelte-rendered children: pages are built as plain DOM by the paginator,
  // so the host is handed over through an attachment rather than bind:this.
  let pagesEl: HTMLElement | undefined;
  let hostReady = $state(false);
  const attachPages = (node: HTMLElement) => {
    pagesEl = node;
    hostReady = true;
    return () => {
      pagesEl = undefined;
      hostReady = false;
    };
  };
  let scroller = $state<HTMLElement>();
  let run = 0;
  let firstLayout = true;
  let printRoot: HTMLElement | undefined;

  $effect(() => {
    const viewport = scroller;
    if (!viewport || typeof ResizeObserver === 'undefined') return;
    const observer = new ResizeObserver(applyInitialZoom);
    observer.observe(viewport);
    return () => observer.disconnect();
  });

  let lastKey = '';
  $effect(() => {
    const key = buildKey;
    if (!hostReady || key === lastKey) return;
    lastKey = key;
    untrack(() => void render());
  });

  async function render(): Promise<void> {
    const current = ++run;
    chosenId = '';
    status = 'loading';
    errorText = '';
    try {
      ensureDocStyles();
      await loadDocFonts();
      if (current !== run || !pagesEl) return;
      const built = content();
      const pages = layout(built.blocks);
      if (current !== run) return;
      pagesEl.replaceChildren(...pages);
      toc = built.toc;
      tocPages = pageNumbers(built.toc, pages);
      pageCount = pages.length;
      status = 'ready';
      // Positions exist only once the pages are shown.
      await tick();
      if (current !== run) return;
      applyInitialZoom();
      updateActive();
    } catch (e) {
      if (current !== run) return;
      status = 'error';
      errorText = e instanceof Error ? e.message : 'The document could not be laid out.';
    }
  }

  function createPage(): DocPageSlot {
    const page = document.createElement('section');
    page.className = 'doc-page';
    const header = document.createElement('div');
    header.className = 'doc-page-header';
    header.append(span(headerLeft), span(headerRight));
    const body = document.createElement('div');
    body.className = 'doc-page-body doc-flow';
    const footer = document.createElement('div');
    footer.className = 'doc-page-footer';
    footer.append(span(footerLeft), span(''));
    page.append(header, body, footer);
    return { page, body };
  }

  function span(text: string): HTMLSpanElement {
    const el = document.createElement('span');
    el.textContent = text;
    return el;
  }

  function layout(blocks: HTMLElement[]): HTMLElement[] {
    const area = document.createElement('div');
    area.setAttribute('aria-hidden', 'true');
    area.style.cssText = 'position:fixed;left:-10000px;top:0;visibility:hidden;pointer-events:none';
    document.body.appendChild(area);
    try {
      const probe = createPage();
      area.appendChild(probe.page);
      const measure: DocMeasure = {
        // The last block's bottom edge (with its margin) must sit 4px inside the body box:
        // zoomed screens round line boxes differently from this 100% measure.
        // (scrollHeight never drops below the box height, so it cannot express the slack.)
        fits: (body) => {
          const last = body.lastElementChild as HTMLElement | null;
          if (!last) return true;
          const bottom =
            last.getBoundingClientRect().bottom +
            (parseFloat(getComputedStyle(last).marginBottom) || 0);
          return bottom <= body.getBoundingClientRect().top + body.clientHeight - 4;
        },
        lines: (el) => {
          probe.body.appendChild(el);
          const height = el.getBoundingClientRect().height;
          const lineHeight = parseFloat(getComputedStyle(el).lineHeight) || 16;
          el.remove();
          return Math.round(height / lineHeight);
        },
      };
      const slots = paginate(
        blocks,
        () => {
          const slot = createPage();
          area.appendChild(slot.page);
          return slot;
        },
        measure
      );
      slots.forEach((slot, index) => {
        slot.page.dataset.docPage = String(index + 1);
        const number = slot.page.querySelector('.doc-page-footer span:last-child');
        if (number) number.textContent = `${index + 1} / ${slots.length}`;
      });
      return slots.map((slot) => {
        slot.page.remove();
        return slot.page;
      });
    } finally {
      area.remove();
    }
  }

  function pageNumbers(items: DocTocItem[], pages: HTMLElement[]): Record<string, number> {
    const numbers: Record<string, number> = {};
    for (const item of items) {
      const page = pages.find((p) => p.querySelector(`#${CSS.escape(item.id)}`));
      if (page?.dataset.docPage) numbers[item.id] = Number(page.dataset.docPage);
    }
    return numbers;
  }

  function isVisible(): boolean {
    return !!root && root.getClientRects().length > 0;
  }

  function preparePrintCopy(): void {
    if (status !== 'ready' || !pagesEl || !isVisible()) return;
    if (document.getElementById(DOC_PRINT_ROOT_ID)) return;
    const copies = [...pagesEl.children].map((page) => page.cloneNode(true) as HTMLElement);
    for (const copy of copies)
      copy.querySelectorAll('[id]').forEach((el) => el.removeAttribute('id'));
    printRoot = document.createElement('div');
    printRoot.id = DOC_PRINT_ROOT_ID;
    printRoot.append(...copies);
    document.body.appendChild(printRoot);
  }

  function removePrintCopy(): void {
    printRoot?.remove();
    printRoot = undefined;
  }

  /**
   * The entry picked in the contents. Sections near the end cannot scroll to the top, so the
   * scroll that a pick causes must not move the mark elsewhere; the reader's own scrolling
   * (wheel, touch, keys, scrollbar) releases it.
   */
  let chosenId = '';

  function updateActive(): void {
    if (!scroller || !pagesEl) return;
    if (chosenId) {
      activeId = chosenId;
      return;
    }
    const box = scroller.getBoundingClientRect();
    const headings = toc.map((item) => ({
      id: item.id,
      top:
        pagesEl!.querySelector(`#${CSS.escape(item.id)}`)?.getBoundingClientRect().top ?? Infinity,
    }));
    let current = toc[0]?.id ?? '';
    for (const heading of headings) if (heading.top <= box.top + 48) current = heading.id;
    // Scrolled to the end: the last sections never reach the top, so take the last one on screen.
    const atEnd =
      scroller.scrollTop > 0 &&
      scroller.scrollTop + scroller.clientHeight >= scroller.scrollHeight - 2;
    if (atEnd) {
      const onScreen = headings.filter((h) => h.top >= box.top && h.top < box.bottom);
      if (onScreen.length > 0) current = onScreen[onScreen.length - 1]!.id;
    }
    activeId = current;
  }

  /** The reader's own scrolling input releases a pick made in the contents. */
  const releaseOnReaderInput = (node: HTMLElement) => {
    const release = () => (chosenId = '');
    const events = ['wheel', 'touchstart', 'pointerdown', 'keydown'] as const;
    for (const name of events) node.addEventListener(name, release, { passive: true });
    return () => {
      for (const name of events) node.removeEventListener(name, release);
    };
  };

  function goTo(id: string): void {
    chosenId = id;
    activeId = id;
    pagesEl?.querySelector(`#${CSS.escape(id)}`)?.scrollIntoView({ block: 'start' });
  }

  function step(direction: 1 | -1): void {
    const index = ZOOMS.findIndex((value) => value >= zoom - 0.001);
    const next =
      ZOOMS[
        Math.min(ZOOMS.length - 1, Math.max(0, (index < 0 ? ZOOMS.length - 1 : index) + direction))
      ];
    if (next) zoom = next;
  }

  function fit(): void {
    if (scroller) zoom = Math.max(0.4, Math.min(2, (scroller.clientWidth - 48) / PAGE_WIDTH_PX));
  }

  function applyInitialZoom(): void {
    if (!firstLayout || status !== 'ready' || !scroller?.clientWidth) return;
    firstLayout = false;
    if (scroller.clientWidth - 48 < PAGE_WIDTH_PX) fit();
  }

  function print(): void {
    preparePrintCopy();
    window.print();
  }

  onMount(() => {
    const onBeforePrint = () => {
      if (!tabId || RouterService.isActiveTab(tabId)) preparePrintCopy();
    };
    window.addEventListener('beforeprint', onBeforePrint);
    window.addEventListener('afterprint', removePrintCopy);
    return () => {
      window.removeEventListener('beforeprint', onBeforePrint);
      window.removeEventListener('afterprint', removePrintCopy);
      removePrintCopy();
    };
  });

  onDestroy(() => {
    run++;
  });
</script>

<div class="flex flex-col h-full min-h-0" bind:this={root} data-testid="doc-view">
  <div
    class="flex items-center gap-2 px-3 py-1.5 border-b border-[var(--color-border-primary)] text-xs"
    role="toolbar"
    aria-label="Document"
  >
    <Button size="sm" variant="ghost" onclick={() => (tocOpen = !tocOpen)}>
      {tocOpen ? 'Hide contents' : 'Contents'}
    </Button>
    <span class="flex-1"></span>
    {#if status === 'ready'}
      <span class="text-[var(--color-text-muted)]" data-testid="doc-page-count"
        >{pageCount} pages</span
      >
    {/if}
    <Button size="sm" variant="ghost" title="Zoom out" onclick={() => step(-1)}>−</Button>
    <span class="w-10 text-center tabular-nums">{Math.round(zoom * 100)}%</span>
    <Button size="sm" variant="ghost" title="Zoom in" onclick={() => step(1)}>+</Button>
    <Button size="sm" variant="ghost" onclick={fit}>Fit</Button>
    <Button size="sm" variant="secondary" disabled={status !== 'ready'} onclick={print}
      >Print</Button
    >
  </div>

  {#if banner}
    <p
      class="px-4 py-2 text-sm bg-[var(--color-warning-50)] text-[var(--color-warning-700)] border-b border-[var(--color-border-primary)]"
      role="status"
    >
      {banner}
    </p>
  {/if}

  <div class="flex flex-1 min-h-0">
    {#if tocOpen && toc.length > 0}
      <nav
        class="w-60 flex-none overflow-y-auto border-r border-[var(--color-border-primary)] bg-[var(--color-bg-secondary)]"
        aria-label="Contents"
      >
        <div class="px-4 pt-4 pb-3 border-b border-[var(--color-border-primary)]">
          <p
            class="text-[10px] font-semibold uppercase tracking-[0.12em] text-[var(--color-accent-text)]"
          >
            {headerRight}
          </p>
          <p
            class="mt-1 text-sm font-semibold leading-snug text-[var(--color-text-primary)] line-clamp-2"
            title={headerLeft}
          >
            {headerLeft}
          </p>
        </div>
        <p
          class="px-4 pt-3 pb-1 text-[10px] font-semibold uppercase tracking-[0.12em] text-[var(--color-text-muted)]"
        >
          Contents
        </p>
        <ol class="px-2 pb-3">
          {#each toc as item, index (item.id)}
            {@const active = activeId === item.id}
            <li>
              <Button
                variant="unstyled"
                onclick={() => goTo(item.id)}
                class="group flex w-full items-center gap-2.5 rounded-md border-l-2 px-2 py-1.5 text-left text-sm transition-colors {active
                  ? 'border-[var(--color-accent-primary)] bg-[var(--color-accent-primary)]/10 text-[var(--color-text-primary)] font-medium'
                  : 'border-transparent text-[var(--color-text-secondary)] hover:bg-[var(--color-bg-tertiary)] hover:text-[var(--color-text-primary)]'}"
                aria-current={active ? 'location' : undefined}
              >
                <span
                  class="flex h-5 w-5 flex-none items-center justify-center rounded text-[10px] font-semibold tabular-nums {active
                    ? 'bg-[var(--color-accent-primary)] text-white'
                    : 'bg-[var(--color-bg-tertiary)] text-[var(--color-text-muted)]'}"
                  aria-hidden="true">{index + 1}</span
                >
                <span class="min-w-0 flex-1 truncate">{item.label}</span>
                {#if tocPages[item.id]}
                  <span
                    class="flex-none text-[11px] tabular-nums text-[var(--color-text-muted)]"
                    title={`Page ${tocPages[item.id]}`}>p.{tocPages[item.id]}</span
                  >
                {/if}
              </Button>
            </li>
          {/each}
        </ol>
      </nav>
    {/if}
    <div
      class="flex-1 min-w-0 overflow-auto bg-[var(--color-surface-200)]"
      bind:this={scroller}
      onscroll={updateActive}
      {@attach releaseOnReaderInput}
    >
      {#if status === 'loading'}
        <div class="flex justify-center py-10"><Spinner size="lg" /></div>
      {:else if status === 'error'}
        <p class="m-6 text-sm text-[var(--color-error)]" role="alert">{errorText}</p>
      {/if}
      <div
        class="flex flex-col gap-6 p-6 w-max mx-auto"
        style:zoom
        style:display={status === 'ready' ? '' : 'none'}
        {@attach attachPages}
        data-testid="doc-pages"
      ></div>
    </div>
  </div>
</div>

<style>
  [data-testid='doc-pages'] :global(.doc-page) {
    box-shadow: 0 1px 4px rgb(0 0 0 / 0.18);
  }
</style>
