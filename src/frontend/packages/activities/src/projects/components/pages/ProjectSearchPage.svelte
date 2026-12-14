<!-- Activity: Projects > Search -->
<script lang="ts">
  import { onDestroy, tick, untrack } from 'svelte';
  import { Badge, Button, FileIcon, Icon, IconButton, Input, TabBar } from '@sddp/ui';
  import {
    Dropdown,
    EmptyState,
    PageShell,
    PageBody,
    RichListItem,
    getTabState,
    setTabState,
  } from '@sddp/shell';
  import { authStore } from '@sddp/shell/auth/stores';
  import ProjectListLayout from '../../../shared/components/sections/ProjectListLayout.svelte';
  import { ApiRequestError, isApiAccessFailure } from '../../../shared/api/fetchWithAuth';
  import { createSearchSnippetSegments } from '../../../search/utils/highlight.utils';
  import {
    ENTITY_TYPE_STYLES,
    type EntityType,
  } from '../../../relationship/types/relationship.types';
  import { PROJECT_PAGE_CONFIG } from '../../types';
  import {
    searchProject,
    type ProjectSearchHit,
    type ProjectSearchOptions,
    type SearchMenu,
  } from '../../services/ProjectSearchService';
  import { openProjectSearchHit } from '../../routing/openProjectSearchHit';
  import {
    browserTimeZone,
    formatActivityDate,
    isActivityDate,
  } from '../../../shared/utils/activity-calendar';

  let {
    projectId,
    projectName = '',
    tabId = '',
    activityDate = '',
  }: {
    projectId: string;
    projectName?: string;
    tabId?: string;
    /** YYYY-MM-DD from the activity calendar: this tab searches the items of that day. */
    activityDate?: string;
  } = $props();
  const instance = $props.id();
  const menuConfig = { ...PROJECT_PAGE_CONFIG, 'ai-chat': { label: 'AI Chat', icon: 'sparkles' } };
  let aiChatsAvailable = $state(false);
  const menus = $derived(
    Object.entries(menuConfig).filter(
      ([id]) => id !== 'search' && (id !== 'ai-chat' || aiChatsAvailable)
    )
  );
  const areas = {
    all: 'All fields',
    title: 'Title or code',
    body: 'Body',
    path: 'Path or metadata',
  };
  const sortLabels = { relevance: 'Relevance', date: 'Recently updated' };
  const quick = ['all', 'specs', 'requirements', 'conversations', 'files'] as const;
  const menuTitles: Record<string, string> = {
    all: 'All',
    specs: 'Specs',
    requirements: 'Requirements',
    conversations: 'Conversations',
    files: 'Files',
  };
  const statusLabels = new Map([
    ['승인', 'Approved'],
    ['게시', 'Published'],
    ['검토 중', 'In review'],
    ['진행 중', 'In progress'],
    ['InReview', 'In review'],
    ['InProgress', 'In progress'],
  ]);
  const entities: Partial<Record<SearchMenu, EntityType>> = {
    specs: 'Spec',
    requirements: 'Requirement',
    conversations: 'Conversation',
    glossary: 'GlossaryTerm',
    artifacts: 'Artifact',
    diagrams: 'Diagram',
    tasks: 'Task',
  };
  const defaults: ProjectSearchOptions = {
    q: '',
    mode: 'AND',
    field: 'all',
    menu: 'all',
    sort: 'relevance',
  };
  type Saved = {
    owner: string;
    options: ProjectSearchOptions;
    shown: number;
    selected: string;
    scroll: number;
  };
  let options = $state({ ...defaults }),
    rows = $state<ProjectSearchHit[]>([]),
    counts = $state<Record<string, number>>({});
  let terms = $state<string[]>([]),
    nextOffset = $state<number | null>(null),
    loading = $state(false),
    loadingMore = $state(false);
  let unavailable = $state(false),
    error = $state(''),
    retryFirstPage = $state(false),
    selected = $state(''),
    restored = $state('');
  let queryInput = $state<HTMLInputElement>(),
    scrollPane: HTMLDivElement;
  let nextCursor: string | null = null;
  let wanted = 10,
    restoreScroll = 0,
    controller: AbortController | undefined;
  const tenant = $derived($authStore.user?.tenantId || ''),
    actor = $derived($authStore.user?.id || '');
  // The day belongs to the tab's address, not to what the tab remembers.
  const day = $derived(isActivityDate(activityDate) ? activityDate : '');
  const key = $derived(tabId || `project-${projectId}-search`),
    owner = $derived(JSON.stringify([tenant, actor, projectId])),
    viewKey = $derived(JSON.stringify([owner, key, day]));
  const text = $derived(options.q),
    mode = $derived(options.mode),
    scope = $derived(options.menu),
    sort = $derived(options.sort),
    area = $derived(options.field);
  const queryWords = $derived(text.match(/"[^"]*"|[()]|[^\s()"]+|"/gu) ?? []);
  const explicitOperators = $derived(queryWords.some((word) => /^(AND|OR)$/i.test(word)));
  const expressionText = $derived.by(() => {
    const parts: string[] = [];
    let afterOperand = false;
    for (const word of queryWords) {
      const operator = /^(AND|OR)$/i.test(word);
      if (afterOperand && !operator && word !== ')') parts.push(explicitOperators ? 'AND' : mode);
      parts.push(word);
      afterOperand = !operator && word !== '(';
    }
    return parts.join(' ');
  });
  const shown = $derived(rows.length);
  const total = $derived(
    scope === 'all' ? Object.values(counts).reduce((a, b) => a + b, 0) : (counts[scope] ?? 0)
  );
  const priorityQuick = $derived(
    quick.map((id) => ({
      id,
      label:
        menuTitles[id] +
        ' ' +
        (id === 'all' ? Object.values(counts).reduce((a, b) => a + b, 0) : (counts[id] ?? 0)),
    }))
  );

  function persist() {
    if (restored !== viewKey) return;
    setTabState<Saved>(key, {
      owner,
      options: { ...options },
      shown: Math.max(10, rows.length),
      selected,
      scroll: scrollPane?.scrollTop ?? 0,
    });
  }
  let timer: ReturnType<typeof setTimeout> | undefined;
  $effect(() => {
    const identity = viewKey,
      tabKey = key;
    untrack(() => {
      if (restored === identity) return;
      const saved = getTabState<Saved>(tabKey);
      const state = saved?.owner === owner ? saved : undefined;
      aiChatsAvailable = false;
      options = { ...(state?.options ?? defaults), activityDate: day || undefined };
      selected = state?.selected ?? '';
      wanted = state?.shown ?? 10;
      restoreScroll = state?.scroll ?? 0;
      restored = identity;
      startSearch();
    });
  });
  function change(key: string, value: string) {
    const names: Record<string, keyof ProjectSearchOptions> = {
      query: 'q',
      scope: 'menu',
      area: 'field',
      mode: 'mode',
      sort: 'sort',
    };
    const property = names[key];
    if (!property || options[property] === value) return;
    options = { ...options, [property]: value };
    wanted = 10;
    restoreScroll = 0;
    selected = '';
    if (scrollPane) scrollPane.scrollTop = 0;
    startSearch();
    persist();
  }
  async function load(
    offset: number,
    request: AbortController,
    state: ProjectSearchOptions,
    pid: string,
    tid: string
  ) {
    const page = await searchProject(
      pid,
      tid,
      state,
      offset,
      request.signal,
      offset ? nextCursor : null
    );
    if (request.signal.aborted) return;
    // A successful continuation can exclude a source that supplied rows on a previous page.
    // Re-read the first page so its rows and facets describe the same searchable sources.
    if (
      offset &&
      (page.filesUnavailable !== unavailable ||
        Boolean(page.aiChatsAvailable) !== aiChatsAvailable ||
        menus.some(([menu]) => (page.counts[menu as SearchMenu] ?? 0) < (counts[menu] ?? 0)))
    ) {
      selected = '';
      wanted = 10;
      restoreScroll = 0;
      startSearch();
      persist();
      return;
    }
    const seen = new Set(offset ? rows.map((row) => row.menu + '/' + row.key) : []);
    rows = [
      ...(offset ? rows : []),
      ...page.items.filter((row) => !seen.has(row.menu + '/' + row.key)),
    ];
    counts = page.counts;
    terms = page.terms;
    nextOffset = page.nextOffset;
    nextCursor = page.nextCursor;
    unavailable = page.filesUnavailable;
    aiChatsAvailable = Boolean(page.aiChatsAvailable);
  }
  function clearResults() {
    rows = [];
    counts = {};
    terms = [];
    nextOffset = null;
    nextCursor = null;
    unavailable = false;
  }
  function searchFailed(cause: unknown) {
    const lostAccess =
      isApiAccessFailure(cause) || (cause instanceof ApiRequestError && cause.status === 404);
    if (lostAccess) {
      clearResults();
      selected = '';
      persist();
    }
    retryFirstPage =
      !lostAccess &&
      !rows.length &&
      (!(cause instanceof ApiRequestError) ||
        cause.status >= 500 ||
        [408, 429].includes(cause.status));
    error = cause instanceof Error ? cause.message : 'Search failed.';
  }
  function startSearch() {
    clearTimeout(timer);
    controller?.abort();
    const state = { ...options },
      pid = projectId,
      tid = tenant;
    const request = new AbortController();
    controller = request;
    clearResults();
    error = '';
    retryFirstPage = false;
    loadingMore = false;
    // A day alone is a search: every item that counts on it.
    const active = (!!state.q.trim() || !!state.activityDate) && !!actor && !!tid;
    loading = active;
    if (!active) return;
    timer = setTimeout(async () => {
      try {
        await load(0, request, state, pid, tid);
        while (!request.signal.aborted && nextOffset !== null && rows.length < wanted)
          await load(nextOffset, request, state, pid, tid);
        if (!request.signal.aborted) {
          await tick();
          if (scrollPane) scrollPane.scrollTop = restoreScroll;
          wanted = 10;
        }
      } catch (e) {
        if (!request.signal.aborted) searchFailed(e);
      } finally {
        if (!request.signal.aborted) loading = false;
      }
    }, 250);
  }
  onDestroy(() => {
    clearTimeout(timer);
    controller?.abort();
  });
  async function more() {
    const request = controller;
    if (loading || loadingMore || !request || request.signal.aborted || nextOffset === null) return;
    loadingMore = true;
    error = '';
    try {
      await load(nextOffset, request, { ...options }, projectId, tenant);
      if (!request.signal.aborted) persist();
    } catch (e) {
      if (!request.signal.aborted) searchFailed(e);
    } finally {
      if (!request.signal.aborted) loadingMore = false;
    }
  }
  function open(row: ProjectSearchHit) {
    selected = row.menu + '/' + row.key;
    persist();
    openProjectSearchHit(projectId, row);
  }
</script>

{#snippet highlight(value: string)}
  {#each createSearchSnippetSegments(value, terms) as part, index (index)}{#if part.highlighted}<mark
        >{part.text}</mark
      >{:else}{part.text}{/if}{/each}
{/snippet}
{#snippet choice(
  id: string,
  label: string,
  active: string,
  action: (id: string) => void,
  count: number | undefined = undefined
)}
  <Button
    variant="unstyled"
    role="menuitemradio"
    aria-checked={active === id}
    class="flex w-full items-center gap-2 px-3 py-1.5 text-sm text-left hover:bg-[var(--color-bg-tertiary)]"
    onclick={() => action(id)}
  >
    <span class="flex-1">{label}</span>
    {#if count !== undefined}<span class="text-xs tabular-nums text-[var(--color-text-tertiary)]"
        >{count}</span
      >{/if}
    {#if active === id}<Icon name="check" size="sm" class="text-[var(--color-accent-text)]" />{/if}
  </Button>
{/snippet}
<div class="workarea" bind:this={scrollPane} onscroll={persist}>
  <PageShell
    ><PageBody noPadding scrollable={false}>
      <div class="query-area">
        <div class="heading">
          <h2>Project Search</h2>
          <span class="micro-label">{projectName}</span><span class="scope-line"
            ><Icon name="layers" size="xs" />{menus.length} search categories</span
          >
        </div>
        <div class="query-line" role="search" aria-label="Search this project">
          <div class="relative flex-1 min-w-0">
            <label for={instance + '-q'} class="sr-only">Project search query</label>
            <Icon
              name="search"
              size="sm"
              class="absolute left-2.5 top-1/2 -translate-y-1/2 text-[var(--color-accent-text)]"
            />
            <Input
              id={instance + '-q'}
              bind:element={queryInput}
              size="sm"
              variant="flat"
              type="text"
              placeholder={day
                ? 'Narrow the items of this day by title, code, or text'
                : 'Search titles, codes, or text'}
              class="pl-8 pr-9 w-full h-9"
              value={text}
              maxlength={240}
              oninput={(e) => change('query', (e.currentTarget as HTMLInputElement).value)}
            />
            {#if text}<IconButton
                icon="x"
                size="sm"
                variant="ghost"
                title="Clear search"
                class="absolute right-1 top-1/2 -translate-y-1/2"
                onclick={() => {
                  change('query', '');
                  queryInput?.focus();
                }}
              />{/if}
          </div>
          <Dropdown position="bottom-right">
            {#snippet trigger({ toggle, open })}
              <Button
                variant="outline"
                size="sm"
                aria-haspopup="menu"
                aria-expanded={open}
                aria-label="Choose search field"
                onclick={toggle}
                ><span>{areas[area]}</span><Icon name="chevron-down" size="xs" /></Button
              >
            {/snippet}
            {#each Object.entries(areas) as [id, label] (id)}{@render choice(
                id,
                label,
                area,
                (id) => change('area', id)
              )}{/each}
          </Dropdown>
        </div>
        {#if day}
          <p class="day-line">
            <Icon name="calendar" size="xs" />
            <span
              >Items of <strong>{formatActivityDate(day)}</strong>, by the day they were created or
              a task was completed</span
            >
            <span class="micro-label">{browserTimeZone()}</span>
          </p>
        {/if}
        <div class="logic-row">
          {#if explicitOperators}
            <span class="micro-label">Custom expression</span>
          {:else}
            <span class="micro-label">Match</span>
            <TabBar
              size="sm"
              variant="pill"
              tabs={[
                { id: 'AND', label: 'All terms (AND)' },
                { id: 'OR', label: 'Any term (OR)' },
              ]}
              activeTab={mode}
              onchange={(value) => change('mode', value)}
            />
          {/if}
          {#if expressionText}<code class="expression" title={expressionText}>{expressionText}</code
            >{/if}
        </div>
        {#if error}<div class="query-error" role="alert">
            <Icon name="alert-circle" size="sm" />{error}
            {#if retryFirstPage}
              <Button variant="outline" size="sm" onclick={startSearch}>Retry search</Button>
            {/if}
          </div>{/if}
      </div>
      <div class="facets">
        <div class="fast-wide">
          <TabBar
            tabs={priorityQuick}
            size="sm"
            activeTab={scope}
            onchange={(id) => change('scope', id)}
          />
        </div>
        <div class="fast-narrow">
          <TabBar
            tabs={priorityQuick.slice(0, 2)}
            size="sm"
            activeTab={scope}
            onchange={(id) => change('scope', id)}
          />
        </div>
        <Dropdown position="bottom-right" menuClass="max-h-80 overflow-y-auto">
          {#snippet trigger({ toggle, open })}
            <Button
              size="sm"
              variant="ghost"
              aria-label="Search categories"
              aria-expanded={open}
              aria-haspopup="menu"
              onclick={toggle}
              >{quick.some((id) => id === scope)
                ? 'Categories'
                : scope === 'all'
                  ? 'All'
                  : menuConfig[scope].label}<Icon name="chevron-down" size="xs" /></Button
            >
          {/snippet}
          {@render choice(
            'all',
            'All',
            scope,
            (id) => change('scope', id),
            Object.values(counts).reduce((a, b) => a + b, 0)
          )}
          {#each menus as [id, m] (id)}{@render choice(
              id,
              m.label,
              scope,
              (id) => change('scope', id),
              counts[id] ?? 0
            )}{/each}
        </Dropdown>
      </div>
      {#if unavailable}<p
          class="px-3 py-1 text-xs text-[var(--color-text-secondary)]"
          role="status"
        >
          The repository is unavailable, so search results omit file contents and paths.
        </p>{/if}
      <ProjectListLayout lines={3}>
        <div class="result-head">
          <div class="outcome" role="status">
            <h3>
              {scope === 'all'
                ? 'Search results'
                : `Results in ${menuTitles[scope] || menuConfig[scope].label}`}
            </h3>
            <strong>{loading ? '…' : total}</strong>{#if !error && rows.length}<span
                class="page-range">Showing 1–{shown}</span
              >{/if}
          </div>
          <Dropdown position="bottom-right">
            {#snippet trigger({ toggle, open })}
              <Button
                variant="ghost"
                size="sm"
                aria-label="Sort search results"
                aria-haspopup="menu"
                aria-expanded={open}
                onclick={toggle}>{sortLabels[sort]}<Icon name="chevron-down" size="xs" /></Button
              >
            {/snippet}
            {#each Object.entries(sortLabels) as [id, label] (id)}{@render choice(
                id,
                label,
                sort,
                (id) => change('sort', id)
              )}{/each}
          </Dropdown>
        </div>
        {#each rows as row (row.menu + '/' + row.key)}
          {@const style = entities[row.menu] ? ENTITY_TYPE_STYLES[entities[row.menu]!] : undefined}
          {@const status = statusLabels.get(row.status) ?? row.status}
          <div data-key={row.key} class="hit">
            <RichListItem
              title={row.title}
              selected={selected === row.menu + '/' + row.key}
              titleClass="font-semibold"
              onclick={() => open(row)}
            >
              {#snippet leading()}
                <span
                  class={'type-icon ' +
                    (style?.color || 'text-[var(--color-text-secondary)]') +
                    ' ' +
                    (style?.bgColor || 'bg-[var(--color-bg-secondary)]')}
                >
                  {#if row.menu === 'files'}<FileIcon path={row.location} size="sm" />{:else}<Icon
                      name={menuConfig[row.menu].icon}
                      size="sm"
                    />{/if}
                </span>
              {/snippet}
              {#snippet titleContent()}{@render highlight(row.title)}{/snippet}
              {#snippet trailing()}
                <span class="status-block">
                  {#if status === 'Approved' || status === 'Published'}<Badge
                      variant="success"
                      size="sm">{status}</Badge
                    >{:else if status === 'In review' || status === 'In progress'}<Badge
                      variant="warning"
                      size="sm">{status}</Badge
                    >{:else}<span>{status}</span>{/if}
                  {#if row.version}<span class="rev">{row.version}</span>{/if}
                </span>
              {/snippet}
              {#snippet badges()}
                <div class="row-lines">
                  <span class="excerpt">{@render highlight(row.snippet)}</span>
                  <span class="origin"
                    ><b>{menuConfig[row.menu].label}</b><i>›</i>{#if row.location}<span
                        class="truncate">{@render highlight(row.location)}</span
                      ><i>›</i>{/if}<span class="truncate"
                      >{@render highlight(
                        row.line ? `Line ${row.line}` : row.code || row.kind
                      )}</span
                    ></span
                  >
                </div>
              {/snippet}
              {#snippet footerMeta()}<span class="updated"
                  >{row.updatedAt.slice(0, 10).replaceAll('-', '.')}</span
                >{/snippet}
            </RichListItem>
          </div>
        {:else}
          {#if !error && !loading}
            <EmptyState
              icon={day && !text.trim() ? 'calendar' : 'search'}
              heading={text.trim()
                ? 'No matching results'
                : day
                  ? 'No items on this day'
                  : 'Search this project'}
              subtext={text.trim()
                ? day
                  ? `Try different terms. This tab searches the items of ${formatActivityDate(day)} only.`
                  : 'Try different terms or search more categories.'
                : day
                  ? `Nothing you can read was created on ${formatActivityDate(day)}, and no task was completed.`
                  : 'Enter a query like token AND (expiration OR renewal).'}
            />
          {/if}
        {/each}
        {#if nextOffset !== null}
          <div class="pager">
            <span>{shown} / {total} results</span><Button
              variant="secondary"
              size="sm"
              disabled={loading || loadingMore}
              onclick={more}
              >{loadingMore ? 'Loading…' : 'Load more'}
              <Icon name="chevron-down" size="xs" /></Button
            >
          </div>
        {/if}
      </ProjectListLayout>
    </PageBody></PageShell
  >
</div>

<style>
  .workarea {
    height: 100%;
    overflow: auto;
    color: var(--color-text-primary);
    background: var(--color-bg-primary);
    container-type: inline-size;
    min-width: 0;
  }
  .scope-line,
  .micro-label,
  .page-range,
  .expression,
  .updated,
  .status-block,
  .pager {
    font-size: var(--text-xs);
    color: var(--color-text-tertiary);
  }
  .scope-line,
  .outcome,
  .logic-row,
  .query-line,
  .query-error,
  .facets,
  .result-head,
  .pager,
  .heading,
  .status-block {
    display: flex;
    align-items: center;
  }
  .scope-line {
    gap: var(--space-2);
    white-space: nowrap;
  }
  .day-line {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: var(--space-2);
    margin-top: var(--space-2);
    font-size: var(--text-sm);
    color: var(--color-text-secondary);
  }
  .day-line strong {
    color: var(--color-text-primary);
  }

  .origin i {
    color: var(--color-border-hover);
    font-style: normal;
  }

  .query-area {
    padding: var(--space-5) var(--space-6) var(--space-3);
    border-bottom: 1px solid var(--color-border-primary);
    background: var(--color-bg-primary);
  }
  .heading {
    flex-wrap: wrap;
    gap: var(--space-1) var(--space-3);
    margin-bottom: var(--space-3);
  }
  .heading .micro-label {
    max-width: 100%;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .heading h2 {
    margin: 0;
    font-size: var(--text-2xl);
    font-weight: 650;
    letter-spacing: -0.035em;
  }
  .scope-line {
    padding-inline-start: var(--space-3);
    border-inline-start: 1px solid var(--color-border-secondary);
  }
  .query-line {
    min-height: var(--space-12);
    gap: var(--space-2);
  }
  .logic-row {
    gap: var(--space-2);
    flex-wrap: wrap;
    margin-top: var(--space-1);
  }
  .micro-label,
  .page-range {
    white-space: nowrap;
  }
  .expression {
    margin-inline-start: auto;
    font-family: var(--font-mono, monospace);
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    max-width: 100%;
  }
  .query-error {
    gap: var(--space-2);
    color: var(--color-error-600);
    font-size: var(--text-sm);
    margin-top: var(--space-2);
  }
  .facets {
    justify-content: space-between;
    gap: var(--space-1);
    padding-inline: var(--space-3);
    border-bottom: 1px solid var(--color-border-primary);
    background: var(--color-bg-primary);
  }
  .fast-narrow {
    display: none;
  }
  .result-head {
    justify-content: space-between;
    gap: var(--space-2);
    padding: var(--space-2) var(--space-6);
    background: var(--color-bg-secondary);
    border-bottom: 1px solid var(--color-border-primary);
  }
  .outcome {
    gap: var(--space-2);
  }
  .outcome h3,
  .outcome strong {
    font-size: var(--text-sm);
    font-weight: 600;
  }
  .outcome strong {
    color: var(--color-accent-text);
    font-variant-numeric: tabular-nums;
  }
  .outcome h3 {
    margin: 0;
  }
  .page-range {
    border-inline-start: 1px solid var(--color-border-secondary);
    padding-inline-start: var(--space-2);
  }
  .hit :global(.rich-list-item) {
    padding-inline: var(--space-6);
  }
  .type-icon {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: var(--space-7);
    height: var(--space-7);
    border-radius: var(--space-1);
    margin-inline-end: var(--space-1);
  }
  .status-block {
    margin-inline-start: auto;
    gap: var(--space-2);
    white-space: nowrap;
  }
  .rev {
    font-family: var(--font-mono, monospace);
  }
  .row-lines {
    min-width: 0;
    display: grid;
    gap: var(--space-1);
    text-align: start;
  }
  .hit :global(.rich-list-item .flex.items-center.justify-between.gap-2.mt-1\.5 > :first-child) {
    min-width: 0;
    flex: 1;
  }
  .excerpt,
  .origin {
    overflow: hidden;
    white-space: nowrap;
    text-overflow: ellipsis;
  }
  .excerpt {
    font-size: var(--text-sm);
    color: var(--color-text-secondary);
  }
  .origin {
    display: flex;
    align-items: center;
    gap: var(--space-1-5);
    font-size: var(--text-xs);
    color: var(--color-text-tertiary);
  }
  .origin b {
    font-weight: 500;
    flex-shrink: 0;
  }
  mark {
    color: inherit;
    background: var(--color-warning-100);
    border-radius: 2px;
  }
  :global(.dark) mark {
    color: var(--color-text-primary);
    background: var(--color-warning-12);
  }
  .updated,
  .pager {
    font-variant-numeric: tabular-nums;
  }
  .updated {
    white-space: nowrap;
  }
  .pager {
    justify-content: space-between;
    gap: var(--space-2);
    padding: var(--space-3) var(--space-6);
    background: var(--color-bg-secondary);
  }
  @container (max-width:600px) {
    .fast-wide {
      display: none;
    }
    .fast-narrow {
      display: block;
    }
    .rev,
    .updated {
      display: none;
    }
    .query-area {
      padding-inline: var(--space-3);
    }
    .result-head,
    .hit :global(.rich-list-item),
    .pager {
      padding-inline: var(--space-3);
    }
    .expression {
      margin-inline-start: 0;
    }
  }
  @container (max-width:400px) {
    .status-block,
    .page-range {
      display: none;
    }
    .facets {
      padding-inline: var(--space-1);
    }
    .logic-row {
      row-gap: var(--space-1);
    }
    .expression {
      flex-basis: 100%;
    }
    .type-icon {
      width: var(--space-6);
      height: var(--space-6);
      margin-inline-end: 0;
    }
  }
</style>
