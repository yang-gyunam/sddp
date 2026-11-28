/**
 * Role constants matching the backend RoleType values this installation uses. The shared roles are
 * below; an edition adds its own system roles through `addSystemRole` while it registers, before the
 * app mounts.
 */

/** Display labels by role value. */
export const ROLE_DISPLAY: Record<string, string> = {
  Admin: 'Admin',
  ProductOwner: 'Product Owner',
  DomainExpert: 'Domain Expert',
  Developer: 'Developer',
  Reviewer: 'Reviewer',
  QATester: 'QA Tester',
};

/** Every role of this installation. */
export const ALL_ROLES: { value: string; label: string }[] = [
  { value: 'Admin', label: 'Admin' },
  { value: 'ProductOwner', label: 'Product Owner' },
  { value: 'DomainExpert', label: 'Domain Expert' },
  { value: 'Developer', label: 'Developer' },
  { value: 'Reviewer', label: 'Reviewer' },
  { value: 'QATester', label: 'QA Tester' },
];

/** Project-assignable roles: system roles are never assigned per project. */
export const PROJECT_ROLES = ALL_ROLES.filter((r) => r.value !== 'Admin');

/** System-only roles and their short badge labels. */
const systemRoleBadges = new Map<string, string>([['Admin', 'Admin']]);

export function getRoleLabel(role: string): string {
  return ROLE_DISPLAY[role] ?? role;
}

export function isSystemRole(role: string): boolean {
  return systemRoleBadges.has(role);
}

/** Short badge label for system-only roles, or null when the role needs no badge. */
export function getSystemRoleBadge(role: string): string | null {
  return systemRoleBadges.get(role) ?? null;
}

/** Adds a system-only role an edition defines. It is listed but never project-assignable. */
export function addSystemRole(value: string, label: string, badge: string): void {
  if (systemRoleBadges.has(value)) return;
  ROLE_DISPLAY[value] = label;
  ALL_ROLES.push({ value, label });
  systemRoleBadges.set(value, badge);
}
