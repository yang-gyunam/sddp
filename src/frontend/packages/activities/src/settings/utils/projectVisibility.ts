import type { ProjectWithBadges } from '../../projects/types';

export interface SettingsProjectSummary {
  id: string;
  name: string;
}

/**
 * Settings uses the same scoped permission as the project update API.
 *
 * The permissions come from the project list summary, which equals
 * GET /projects/{id}/capabilities for each project. A project without them is hidden.
 */
export function getVisibleSettingsProjects(
  projects: ProjectWithBadges[],
  tenantId: string
): SettingsProjectSummary[] {
  if (!tenantId) return [];
  return projects
    .filter(
      (project) =>
        project.tenantId === tenantId &&
        project.authority?.canWrite === true &&
        project.authority.permissions.includes('project:update')
    )
    .map((project) => ({ id: project.id, name: project.name }));
}

export function canAccessSettingsProject(
  visibleProjects: SettingsProjectSummary[],
  projectId: string | null
): boolean {
  if (!projectId) return false;
  return visibleProjects.some((project) => project.id === projectId);
}
