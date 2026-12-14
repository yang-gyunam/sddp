import { fetchWithAuth } from '../../shared/api';
import { browserTimeZone } from '../../shared/utils/activity-calendar';
import type { ProjectActivityCalendar, ProjectPageType } from '../types';

export type SearchMenu = Exclude<ProjectPageType, 'search'> | 'ai-chat';
export interface ProjectSearchHit {
  menu: SearchMenu;
  key: string;
  target: string;
  kind: string;
  title: string;
  code: string;
  snippet: string;
  location: string;
  status: string;
  version: string;
  updatedAt: string;
  line?: number | null;
  createdAt?: string | null;
  revision?: string | null;
}
export interface ProjectSearchPage {
  items: ProjectSearchHit[];
  counts: Partial<Record<SearchMenu, number>>;
  nextOffset: number | null;
  nextCursor: string | null;
  terms: string[];
  filesUnavailable: boolean;
  aiChatsAvailable?: boolean;
}
export interface ProjectSearchOptions {
  q: string;
  mode: 'AND' | 'OR';
  field: 'all' | 'title' | 'body' | 'path';
  menu: SearchMenu | 'all';
  sort: 'relevance' | 'date';
  /** YYYY-MM-DD: only the items that count on that day. The text is then optional. */
  activityDate?: string;
}
export function searchProject(
  projectId: string,
  tenantId: string,
  options: ProjectSearchOptions,
  offset: number,
  signal: AbortSignal,
  cursor?: string | null
) {
  const { activityDate, ...conditions } = options;
  const params = new URLSearchParams({ ...conditions, offset: String(offset) });
  if (activityDate) {
    // The day is divided where the reader is; the same browser reads its zone again.
    params.set('activityDate', activityDate);
    params.set('timeZone', browserTimeZone());
    if (!conditions.q.trim()) params.delete('q');
  }
  if (cursor) params.set('cursor', cursor);
  return fetchWithAuth<ProjectSearchPage>(
    `/projects/${encodeURIComponent(projectId)}/search?${params}`,
    { projectId, tenantId, signal }
  );
}

/** How many readable items count on each day from `from` to `to` (at most 366 days). */
export function readProjectActivityCalendar(
  projectId: string,
  tenantId: string,
  range: { from: string; to: string },
  timeZone: string,
  signal?: AbortSignal
) {
  const params = new URLSearchParams({ from: range.from, to: range.to, timeZone });
  return fetchWithAuth<ProjectActivityCalendar>(
    `/projects/${encodeURIComponent(projectId)}/activity-calendar?${params}`,
    { projectId, tenantId, signal }
  );
}
