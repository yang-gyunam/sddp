/**
 * Dashboard Store
 * Manages dashboard data and state
 */

import { createStore } from '@sddp/shell/core';
import type {
  MyDashboard,
  SystemDashboard,
  ProjectDashboard,
  ActivityLogEntry,
  DashboardWidgets,
  NotificationItem,
} from '../types';

interface DashboardState {
  myDashboard: MyDashboard | null;
  systemDashboard: SystemDashboard | null;
  projectDashboards: Map<string, ProjectDashboard>;
  loading: boolean;
  error: string | null;
  widgets: DashboardWidgets | null;
  widgetsLoading: boolean;
  widgetsError: string | null;
  notifications: NotificationItem[];
  unreadCount: number;
  notificationsLoading: boolean;
}

const initialState: DashboardState = {
  myDashboard: null,
  systemDashboard: null,
  projectDashboards: new Map(),
  loading: false,
  error: null,
  widgets: null,
  widgetsLoading: false,
  widgetsError: null,
  notifications: [],
  unreadCount: 0,
  notificationsLoading: false,
};

const knownNotificationIds = new Set<string>();
// Counts the changes made here to the loaded notifications: one that arrived, one marked read. A page requested
// before a change is older than the list, and putting it in would drop the change.
let notificationChanges = 0;
// A newer refresh or a store reset supersedes the whole load, including its retries.
let notificationLoad = 0;

export const dashboardStore = createStore<DashboardState>(initialState);

// Actions
export function setMyDashboard(dashboard: MyDashboard): void {
  dashboardStore.update((state) => ({
    ...state,
    myDashboard: dashboard,
    loading: false,
    error: null,
  }));
}

export function setSystemDashboard(dashboard: SystemDashboard): void {
  dashboardStore.update((state) => ({
    ...state,
    systemDashboard: dashboard,
    loading: false,
    error: null,
  }));
}

export function setProjectDashboard(projectId: string, dashboard: ProjectDashboard): void {
  dashboardStore.update((state) => {
    const projectDashboards = new Map(state.projectDashboards);
    projectDashboards.set(projectId, dashboard);
    return {
      ...state,
      projectDashboards,
      loading: false,
      error: null,
    };
  });
}

export function setWidgets(widgets: DashboardWidgets): void {
  dashboardStore.update((state) => ({
    ...state,
    widgets,
    widgetsLoading: false,
    widgetsError: null,
  }));
}

export function setWidgetsLoading(loading: boolean): void {
  dashboardStore.update((state) => ({
    ...state,
    widgetsLoading: loading,
    widgetsError: loading ? null : state.widgetsError,
  }));
}

export function setWidgetsError(error: string | null): void {
  dashboardStore.update((state) => ({
    ...state,
    widgetsLoading: false,
    widgetsError: error,
  }));
}

export function setDashboardLoading(loading: boolean): void {
  dashboardStore.update((state) => ({
    ...state,
    loading,
    error: loading ? null : state.error,
  }));
}

export function setDashboardError(error: string | null): void {
  dashboardStore.update((state) => ({
    ...state,
    loading: false,
    error,
  }));
}

export function addActivity(activity: ActivityLogEntry): void {
  dashboardStore.update((state) => {
    // Add to My Dashboard
    if (state.myDashboard) {
      const recentActivities = [activity, ...state.myDashboard.recentActivities].slice(0, 10);
      return {
        ...state,
        myDashboard: {
          ...state.myDashboard,
          recentActivities,
        },
      };
    }

    // Add to System Dashboard
    if (state.systemDashboard) {
      const recentActivities = [activity, ...state.systemDashboard.recentActivities].slice(0, 10);
      return {
        ...state,
        systemDashboard: {
          ...state.systemDashboard,
          recentActivities,
        },
      };
    }

    // Add to Project Dashboard
    if (activity.projectId && state.projectDashboards.has(activity.projectId)) {
      const projectDashboard = state.projectDashboards.get(activity.projectId)!;
      const recentActivities = [activity, ...projectDashboard.recentActivities].slice(0, 10);
      const projectDashboards = new Map(state.projectDashboards);
      projectDashboards.set(activity.projectId, {
        ...projectDashboard,
        recentActivities,
      });
      return {
        ...state,
        projectDashboards,
      };
    }

    return state;
  });
}

// Notification Actions

/**
 * Replaces the loaded notifications with a page from the server. `requestedAt` is the value of
 * `notificationRevision()` read before the request; when a change was made since, the page is older than the
 * list and is not put in. Returns whether it was.
 */
export function setNotifications(
  notifications: NotificationItem[],
  unreadCount: number,
  requestedAt?: number
): boolean {
  if (requestedAt !== undefined && requestedAt !== notificationChanges) return false;
  notificationChanges++;
  for (const item of notifications) knownNotificationIds.add(item.id);
  dashboardStore.update((state) => ({
    ...state,
    notifications,
    unreadCount,
    notificationsLoading: false,
  }));
  return true;
}

export function notificationRevision(): number {
  return notificationChanges;
}

/**
 * Loads the first page of notifications. A page that a change overtook is requested again, up to three times
 * in all; after that the list keeps what it has and the next refresh brings it up to date.
 */
export async function loadNotifications(
  fetchPage: () => Promise<{ notifications: NotificationItem[]; unreadCount: number }>,
  isCurrent: () => boolean = () => true
): Promise<boolean> {
  const load = ++notificationLoad;
  const current = () => load === notificationLoad && isCurrent();
  try {
    for (let attempt = 0; attempt < 3; attempt++) {
      const requestedAt = notificationChanges;
      const page = await fetchPage();
      if (!current()) return false;
      if (setNotifications(page.notifications, page.unreadCount, requestedAt)) return true;
    }
  } catch (error) {
    if (!current()) return false;
    setNotificationsLoading(false);
    throw error;
  }
  setNotificationsLoading(false);
  return false;
}

export function setNotificationsLoading(loading: boolean): void {
  dashboardStore.update((state) => ({
    ...state,
    notificationsLoading: loading,
  }));
}

export function addNotification(item: NotificationItem): boolean {
  let inserted = false;
  dashboardStore.update((state) => {
    const existing = state.notifications.find((notification) => notification.id === item.id);
    if (!existing) {
      // A partial HTTP refresh may have moved this item off the loaded page.
      if (knownNotificationIds.has(item.id)) return state;
      knownNotificationIds.add(item.id);
      inserted = true;
      notificationChanges++;
      return {
        ...state,
        notifications: [item, ...state.notifications],
        unreadCount: state.unreadCount + (item.isRead ? 0 : 1),
      };
    }
    const updated = { ...existing, ...item, isRead: existing.isRead || item.isRead };
    notificationChanges++;
    return {
      ...state,
      notifications: state.notifications.map((notification) =>
        notification.id === item.id ? updated : notification
      ),
      unreadCount: Math.max(0, state.unreadCount - (!existing.isRead && updated.isRead ? 1 : 0)),
    };
  });
  return inserted;
}

export function markNotificationRead(id: string): void {
  notificationChanges++;
  dashboardStore.update((state) => {
    const notifications = state.notifications.map((n) =>
      n.id === id ? { ...n, isRead: true } : n
    );
    const unreadCount = notifications.filter((n) => !n.isRead).length;
    return { ...state, notifications, unreadCount };
  });
}

export function markAllNotificationsRead(): void {
  notificationChanges++;
  dashboardStore.update((state) => ({
    ...state,
    notifications: state.notifications.map((n) => ({ ...n, isRead: true })),
    unreadCount: 0,
  }));
}

export function clearDashboardData(): void {
  knownNotificationIds.clear();
  notificationLoad++;
  notificationChanges++;
  dashboardStore.reset();
}

// Selectors
export function getMyDashboard(): MyDashboard | null {
  return dashboardStore.get().myDashboard;
}

export function getSystemDashboard(): SystemDashboard | null {
  return dashboardStore.get().systemDashboard;
}

export function getProjectDashboard(projectId: string): ProjectDashboard | null {
  return dashboardStore.get().projectDashboards.get(projectId) || null;
}

export function isDashboardLoading(): boolean {
  return dashboardStore.get().loading;
}

export function getDashboardError(): string | null {
  return dashboardStore.get().error;
}

export function getDashboardState(): DashboardState {
  return dashboardStore.get();
}

export function subscribeDashboard(
  listener: (state: DashboardState, prevState: DashboardState) => void
): () => void {
  return dashboardStore.subscribe(listener);
}

export function resetDashboardStore(): void {
  clearDashboardData();
}

export type { DashboardState };
