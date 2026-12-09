// @sddp/auth - Authentication Types

/**
 * User entity
 */
export interface User {
  id: string;
  username: string;
  email: string;
  displayName: string;
  tenantId: string;
  roles: string[];
  permissions: string[];
  avatarUrl?: string;
  createdAt: string;
  updatedAt: string;
}

/**
 * Authentication state
 */
export interface AuthState {
  user: User | null;
  isAuthenticated: boolean;
  isLoading: boolean;
  requirePasswordChange?: boolean;
  /** Changes when a different authenticated session is established or the current one ends. */
  sessionGeneration?: number;
  /** Same-origin start URL for a server-managed browser session. */
  signInUrl?: string;
  /** Tenants available to a verified browser session before a tenant is selected. */
  signInTenantIds?: string[];
  /**
   * 'unavailable' means a refresh could not reach the server -- the session is still believed
   * good and nothing was cleared. 'replaced' makes the workspace restart under the new login.
   */
  sessionStatus?: 'checking' | 'active' | 'anonymous' | 'expired' | 'unavailable' | 'replaced';
}

/**
 * Login request
 */
export interface LoginRequest {
  username: string;
  password: string;
  tenantId?: string;
}

/**
 * Auth user info from login/refresh response
 */
export interface AuthUserInfo {
  id: string;
  username: string;
  displayName: string;
  tenantId: string;
  roles: string[];
  permissions: string[];
}

/**
 * Login response
 */
export interface LoginResponse {
  accessToken: string;
  expiresIn: number;
  user: AuthUserInfo;
  requirePasswordChange?: boolean;
}
