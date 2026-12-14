/** URL history belongs to the router; detail selections normally belong to their tab. */
import { get } from 'svelte/store';
import { getTabRouteSearch, setTabRouteSearch } from '../stores/tab-state.store';
import { tabActions, tabsStore, globalActiveTab } from '../stores/tabs.store';

export class RouterService {
  private static initialized = false;
  private static unsubscribeTab: (() => void) | null = null;
  private static isNavigating = false;
  private static onNavigateToPath: ((path: string) => void) | null = null;
  private static pending: { path: string; search: string } | null = null;

  static setNavigateHandler(handler: (path: string) => void): void {
    this.onNavigateToPath = handler;
  }

  static initialize(): () => void {
    if (this.initialized) return () => {};
    this.initialized = true;
    this.pending = { path: window.location.pathname, search: window.location.search };
    window.addEventListener('popstate', this.handlePopState);
    // A restored tab must not overwrite a directly opened URL during subscription.
    this.isNavigating = true;
    try {
      let previousIdentity = '';
      let previousGroupId = '';
      this.unsubscribeTab = globalActiveTab.subscribe((tab) => {
        const identity = tab ? `${tab.id}:${tab.path || '/'}` : '';
        const groupId = tabsStore.get().activeGroupId;
        const changed = identity !== previousIdentity;
        const groupChanged = groupId !== previousGroupId;
        previousIdentity = identity;
        previousGroupId = groupId;
        // Content/read-state updates are not navigation. In particular, they must
        // not cancel an async destination lookup by restoring the source URL.
        if (!tab || this.isNavigating) return;
        if (!changed) {
          if (groupChanged) this.stampLocation();
          return;
        }
        const path = tab.path || '/';
        const search =
          this.pending?.path === path ? this.pending.search : getTabRouteSearch(tab.id, path);
        this.pending = null;
        this.writeUrl(path + search, false);
      });
      if (window.location.pathname !== '/')
        this.activatePath(window.location.pathname, window.history.state);
      this.rememberLocation();
      this.stampLocation();
    } finally {
      this.isNavigating = false;
    }
    return () => this.cleanup();
  }

  /** Only the active tab may consume the browser's detail selection. */
  static isActiveTab(tabId: string): boolean {
    return get(globalActiveTab)?.id === tabId;
  }

  /**
   * The tab identity for the current URL. Doc tabs include their query, and a project search
   * for one day of the activity calendar includes the day, so each day opens in its own tab
   * and the plain search tab keeps its conditions.
   */
  static getCurrentTabPath(pathname = window.location.pathname): string {
    return this.tabPathOf(pathname, window.location.search);
  }

  /** The tab identity of an address: its pathname and the part of its query that names the tab. */
  private static tabPathOf(pathname: string, search: string): string {
    if (/^\/project\/[^/]+\/search$/.test(pathname)) {
      const day = this.activityDay(search);
      return day ? `${pathname}?activityDate=${day}` : pathname;
    }
    if (!/^\/project\/[^/]+\/doc\//.test(pathname)) return pathname;

    const params = new URLSearchParams(search);
    params.sort();
    const query = params.toString();
    return query ? `${pathname}?${query}` : pathname;
  }

  /** A real calendar day (YYYY-MM-DD) in the activityDate parameter, or null. */
  private static activityDay(search: string): string | null {
    const day = new URLSearchParams(search).get('activityDate') ?? '';
    if (!/^\d{4}-\d{2}-\d{2}$/.test(day)) return null;
    const time = Date.parse(`${day}T00:00:00Z`);
    // Some engines roll February 30 over to March; the day must read back as it was written.
    return Number.isFinite(time) && new Date(time).toISOString().startsWith(day) ? day : null;
  }

  private static rememberLocation(): void {
    const tab = get(globalActiveTab);
    if (tab?.path === this.getCurrentTabPath() && tab.path.includes('?')) {
      this.pending = null;
      return;
    }
    if (tab?.path === window.location.pathname) {
      setTabRouteSearch(tab.id, window.location.pathname, window.location.search);
      this.pending = null;
    } else {
      this.pending = { path: window.location.pathname, search: window.location.search };
    }
  }

  private static stampLocation(): void {
    const tab = get(globalActiveTab);
    if (tab?.path !== this.getCurrentTabPath()) return;
    window.history.replaceState(
      { ...window.history.state, tabId: tab.id, groupId: tabsStore.get().activeGroupId },
      '',
      window.location.href
    );
  }

  private static notify(): void {
    window.dispatchEvent(new Event('sddp:routechange'));
  }

  private static activatePath(path: string, owner?: { tabId?: string; groupId?: string }): void {
    const state = get(tabsStore);
    const tabPath = this.getCurrentTabPath();
    // Tab IDs survive moving between groups; prefer the recorded tab wherever it lives.
    const originalGroup = state.groups.find((g) =>
      g.tabs.some((t) => t.id === owner?.tabId && t.path === tabPath)
    );
    const group = originalGroup || state.groups.find((g) => g.id === state.activeGroupId);
    const tab =
      originalGroup?.tabs.find((t) => t.id === owner?.tabId) ||
      group?.tabs.find((t) => t.path === tabPath);
    if (tab && group) tabActions.switchToTab(tab.id, group.id);
    else this.onNavigateToPath?.(path);
  }

  private static handlePopState = (): void => {
    this.isNavigating = true;
    try {
      this.activatePath(window.location.pathname, window.history.state);
      this.rememberLocation();
      this.stampLocation();
    } finally {
      this.isNavigating = false;
    }
    this.notify();
  };

  private static writeUrl(path: string, replace: boolean): void {
    if (
      window.location.pathname + window.location.search === path &&
      window.history.state?.tabId === get(globalActiveTab)?.id
    )
      return;
    if (replace) window.history.replaceState({ path }, '', path);
    else window.history.pushState({ path }, '', path);
    this.rememberLocation();
    this.stampLocation();
    this.notify();
  }

  static navigate(path: string): void {
    this.isNavigating = true;
    try {
      this.writeUrl(path, false);
      this.activatePath(window.location.pathname);
      this.rememberLocation();
      this.stampLocation();
    } finally {
      this.isNavigating = false;
    }
    this.notify();
  }

  /** Set detail selection without changing the owning tab's pathname. */
  static selectItem(
    id: string | null,
    tabId?: string,
    detailQuery?: Record<string, string | null>
  ): void {
    if (tabId && !this.isActiveTab(tabId)) {
      const group = get(tabsStore).groups.find((g) => g.tabs.some((t) => t.id === tabId));
      if (!group) return;
      this.isNavigating = true;
      try {
        tabActions.switchToTab(tabId, group.id);
      } finally {
        this.isNavigating = false;
      }
    }
    const tab = get(globalActiveTab);
    const tabPath = tab?.path || window.location.pathname;
    // A Doc tab and a search for one day carry a query in their path: it names the tab.
    const mark = tabPath.indexOf('?');
    const pathname = mark < 0 ? tabPath : tabPath.slice(0, mark);
    const here =
      (!window.history.state?.tabId || window.history.state.tabId === tab?.id) &&
      (!tab || this.getCurrentTabPath() === tabPath);
    const query = new URLSearchParams(
      here
        ? window.location.search
        : (tab && getTabRouteSearch(tab.id, tabPath)) || (mark < 0 ? '' : tabPath.slice(mark))
    );
    if (id) query.set('id', id);
    else query.delete('id');
    for (const [key, value] of Object.entries(detailQuery ?? {})) {
      if (value !== null) query.set(key, value);
      else query.delete(key);
    }
    const search = query.toString();
    // The address must still name this tab. Every parameter of a Doc tab names it, so a Doc tab
    // takes no selection.
    if (tab && this.tabPathOf(pathname, search) !== tabPath) return;
    this.writeUrl(pathname + (search ? `?${search}` : ''), false);
  }

  /** TabFactory may synchronize a pathname after tab activation. Keep its detail query. */
  static replace(path: string): void {
    const tab = get(globalActiveTab);
    const search =
      this.pending?.path === path
        ? this.pending.search
        : tab?.path === path
          ? getTabRouteSearch(tab.id, path)
          : '';
    const target = path.includes('?') ? path : path + search;
    this.writeUrl(target, true);
  }

  static back(): void {
    window.history.back();
  }
  static forward(): void {
    window.history.forward();
  }
  static getCurrentPath(): string {
    return window.location.pathname;
  }

  private static cleanup(): void {
    window.removeEventListener('popstate', this.handlePopState);
    this.unsubscribeTab?.();
    this.unsubscribeTab = null;
    this.initialized = false;
    this.isNavigating = false;
    this.pending = null;
    this.onNavigateToPath = null;
  }
}

/**
 * Path matcher utility
 */
export class PathMatcher {
  /**
   * Match a path pattern with parameters
   * Example: matchPath('/project/:id/specs', '/project/123/specs')
   * Returns: { id: '123' }
   */
  static matchPath(pattern: string, path: string): Record<string, string> | null {
    const patternParts = pattern.split('/').filter(Boolean);
    const pathParts = path.split('/').filter(Boolean);

    if (patternParts.length !== pathParts.length) {
      return null;
    }

    const params: Record<string, string> = {};

    for (let i = 0; i < patternParts.length; i++) {
      const patternPart = patternParts[i];
      const pathPart = pathParts[i];

      if (!patternPart || !pathPart) continue;

      if (patternPart.startsWith(':')) {
        // Parameter
        const paramName = patternPart.slice(1);
        params[paramName] = pathPart;
      } else if (patternPart !== pathPart) {
        // Literal mismatch
        return null;
      }
    }

    return params;
  }

  /**
   * Build a path from pattern and parameters
   * Example: buildPath('/project/:id/specs', { id: '123' })
   * Returns: '/project/123/specs'
   */
  static buildPath(pattern: string, params: Record<string, string>): string {
    let path = pattern;
    for (const [key, value] of Object.entries(params)) {
      path = path.replace(`:${key}`, value);
    }
    return path;
  }
}
