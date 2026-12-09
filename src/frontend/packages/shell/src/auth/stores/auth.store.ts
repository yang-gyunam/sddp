/**
 * Auth Store - Authentication State Management
 * Stores access token in memory (NOT localStorage for security)
 * Refresh token is held only in a Secure, HttpOnly, SameSite cookie.
 */

import { createStore, config, type Store } from '../../core/services';
import type { User, AuthState, LoginRequest, LoginResponse } from '../types';

// Initial auth state - isLoading starts true until initial auth check completes
const initialAuthState: AuthState = {
  user: null,
  isAuthenticated: false,
  isLoading: true,
  sessionStatus: 'checking',
};

// Create the auth store (no persistence - access token stays in memory)
const authStore: Store<AuthState> = createStore<AuthState>(initialAuthState);

// Store access token in memory (not persisted)
let accessToken: string | null = null;
let tokenExpiresAt: number | null = null;
let refreshPromise: Promise<RefreshOutcome> | null = null;
const csrfCookieName = '__Host-sddp-csrf';
const databaseSessionCookieName = '__Host-sddp-session-generation';
let sessionGeneration = 0;
let knownSessionMarker: string | null = null;
let signingOut = false;

export interface CookieSessionEndpoints {
  signInUrl: string;
  sessionUrl: string;
  logoutUrl: string;
  tenantUrl: string;
}

let discoverCookieSession: (() => Promise<CookieSessionEndpoints | null>) | undefined;
let cookieSession: CookieSessionEndpoints | null = null;
let cookieSessionRevision = 0;

/** A protected edition can register a same-origin browser session before application startup. */
export function registerCookieSessionDiscovery(
  discover: () => Promise<CookieSessionEndpoints | null>
): void {
  discoverCookieSession = discover;
}

function readCookie(name: string): string | null {
  if (typeof document === 'undefined') return null;

  const prefix = `${name}=`;
  const cookie = document.cookie
    .split(';')
    .map((value) => value.trim())
    .find((value) => value.startsWith(prefix));

  if (!cookie) return null;
  try {
    return decodeURIComponent(cookie.slice(prefix.length)) || null;
  } catch {
    return null;
  }
}

function getCsrfHeader(token = readCookie(csrfCookieName)): Record<string, string> {
  return token ? { 'X-CSRF-Token': token } : {};
}

function getSessionMarker(): string | null {
  // A Keycloak SDDP ticket already has a CSRF marker that lasts for the life of the ticket.
  return readCookie(cookieSession ? csrfCookieName : databaseSessionCookieName);
}

function replaceWorkspaceSession(): void {
  cookieSessionRevision++;
  clearLocalAuthState('replaced');
}

function hasReplacedBrowserSession(): boolean {
  const state = authStore.get();
  if (state.sessionStatus === 'replaced') return true;
  if (!state.isAuthenticated || signingOut || getSessionMarker() === knownSessionMarker)
    return false;

  replaceWorkspaceSession();
  return true;
}

function setAuthenticatedState(state: AuthState, newLogin = false): boolean {
  const previous = authStore.get();
  const marker = getSessionMarker();
  const sessionChanged =
    previous.user?.id !== state.user?.id ||
    previous.user?.tenantId !== state.user?.tenantId ||
    knownSessionMarker !== marker;
  if (!newLogin && previous.isAuthenticated && sessionChanged) {
    replaceWorkspaceSession();
    return false;
  }
  if (newLogin || !previous.isAuthenticated) {
    sessionGeneration++;
  }
  knownSessionMarker = marker;
  authStore.set({ ...state, sessionGeneration });
  return true;
}

/** Capture the authenticated browser session without exposing a cookie or freezing a bearer token. */
export function captureAuthenticatedSession(): (() => boolean) | null {
  const { isAuthenticated, user } = authStore.get();
  const marker = getSessionMarker();
  if (
    signingOut ||
    !isAuthenticated ||
    !user?.id ||
    !user.tenantId ||
    marker !== knownSessionMarker
  )
    return null;

  const generation = sessionGeneration;
  const userId = user.id;
  const tenantId = user.tenantId;
  return () => {
    const current = authStore.get();
    return (
      current.isAuthenticated &&
      current.user?.id === userId &&
      current.user.tenantId === tenantId &&
      sessionGeneration === generation &&
      getSessionMarker() === marker
    );
  };
}

/**
 * Get current auth state
 */
export function getAuthState(): AuthState {
  return authStore.get();
}

/**
 * Get access token (from memory)
 */
export function getAccessToken(): string | null {
  // Check if token is expired
  if (tokenExpiresAt && Date.now() > tokenExpiresAt) {
    accessToken = null;
    tokenExpiresAt = null;
  }
  return accessToken;
}

/**
 * Check if user is authenticated
 */
export function isAuthenticated(): boolean {
  return authStore.get().isAuthenticated && getSessionHeaders() !== null;
}

/** Hub HTTP requests use cookies in both modes and need CSRF only for an active browser session. */
export function getBrowserSessionCsrfHeaders(): Record<string, string> {
  return cookieSession ? (getSessionHeaders('POST') ?? {}) : {};
}

/** Return headers for the active transport, or null when there is no usable session. */
export function getSessionHeaders(method = 'GET'): Record<string, string> | null {
  if (signingOut || hasReplacedBrowserSession()) return null;
  if (cookieSession) {
    if (!authStore.get().isAuthenticated) return null;
    if (['GET', 'HEAD', 'OPTIONS'].includes(method.toUpperCase())) return {};
    // The server checks this marker against the ticket attached when the browser sends the request.
    return knownSessionMarker ? { 'X-CSRF-Token': knownSessionMarker } : null;
  }
  const token = getAccessToken();
  return token ? { Authorization: `Bearer ${token}` } : null;
}

/**
 * Set loading state
 */
export function setLoading(loading: boolean): void {
  authStore.update((state) => ({
    ...state,
    isLoading: loading,
  }));
}

/**
 * Login with username and password
 */
export class TenantSelectionRequiredError extends Error {
  constructor(public readonly tenantIds: string[]) {
    super('Select a tenant to continue signing in.');
    this.name = 'TenantSelectionRequiredError';
  }
}

export async function login(credentials: LoginRequest): Promise<LoginResponse> {
  if (hasReplacedBrowserSession()) throw new Error('Your sign-in changed in another tab.');
  if (cookieSession || discoverCookieSession) {
    throw new Error('Use the sign-in method configured for this installation.');
  }
  setLoading(true);

  try {
    const response = await fetch(`${config.getBaseApiUrl()}/auth/login`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
      },
      credentials: 'include',
      body: JSON.stringify(credentials),
    });

    if (!response.ok) {
      const error = (await response.json().catch(() => ({}))) as Record<string, unknown>;
      const selection = error.data as { tenantIds?: unknown } | undefined;
      if (
        response.status === 409 &&
        error.errorCode === 'TENANT_SELECTION_REQUIRED' &&
        Array.isArray(selection?.tenantIds) &&
        selection.tenantIds.length > 1 &&
        selection.tenantIds.every((id): id is string => typeof id === 'string')
      ) {
        throw new TenantSelectionRequiredError(selection.tenantIds);
      }
      const retryAfter = response.headers?.get?.('Retry-After');
      const rateLimitMessage = retryAfter
        ? `Too many sign-in attempts. Try again in ${retryAfter} seconds.`
        : 'Too many sign-in attempts. Please try again later.';
      const message =
        (error.errorMessage as string | undefined) ||
        (error.message as string | undefined) ||
        (response.status === 429 ? rateLimitMessage : 'Login failed');
      throw new Error(message);
    }

    const json = (await response.json()) as Record<string, unknown>;

    // Handle both wrapped (ApiResponse) and direct response formats
    // Also handle both camelCase and PascalCase from backend
    const data = (json.data || json.Data) as Record<string, unknown> | undefined;

    if (!data) {
      console.error('Login response:', json);
      throw new Error('Invalid login response format');
    }

    // Handle both camelCase and PascalCase field names
    const accessTokenValue = (data.accessToken || data.AccessToken) as string | undefined;
    const expiresInValue = (data.expiresIn || data.ExpiresIn || 1800) as number;
    const userData = (data.user || data.User) as Record<string, unknown> | undefined;

    if (!accessTokenValue) {
      console.error('Login response data:', data);
      throw new Error('No access token in response');
    }

    // Store access token in memory (NOT localStorage)
    accessToken = accessTokenValue;
    tokenExpiresAt = Date.now() + expiresInValue * 1000;

    // Update auth state with user info
    // Handle both camelCase and PascalCase for user fields
    const u = userData ?? {};
    const user: User = {
      id: (u.id ?? u.Id ?? '') as string,
      username: (u.username ?? u.Username ?? '') as string,
      email: '', // Not provided in auth response
      displayName: (u.displayName ?? u.DisplayName ?? '') as string,
      tenantId: (u.tenantId ?? u.TenantId ?? '') as string,
      roles: (u.roles ?? u.Roles ?? []) as string[],
      permissions: (u.permissions ?? u.Permissions ?? []) as string[],
      createdAt: new Date().toISOString(),
      updatedAt: new Date().toISOString(),
    };

    const requirePasswordChange = (data.requirePasswordChange ??
      data.RequirePasswordChange ??
      false) as boolean;

    cookieSessionRevision++;
    setAuthenticatedState(
      {
        user,
        isAuthenticated: true,
        isLoading: false,
        requirePasswordChange,
        sessionStatus: 'active',
      },
      true
    );

    return {
      accessToken: accessTokenValue,
      expiresIn: expiresInValue,
      user,
      requirePasswordChange,
    } as LoginResponse;
  } catch (error) {
    setLoading(false);
    throw error;
  }
}

/**
 * Logout - clear tokens and state
 */
export async function logout(): Promise<void> {
  const headers =
    cookieSession && authStore.get().isAuthenticated
      ? getCsrfHeader(knownSessionMarker)
      : getCsrfHeader();
  if (hasReplacedBrowserSession()) throw new Error('Your sign-in changed in another tab.');
  cookieSessionRevision++;
  signingOut = true;
  authStore.update((state) => ({ ...state, sessionGeneration: ++sessionGeneration }));
  try {
    // Call logout endpoint to invalidate refresh token
    const response = await fetch(
      cookieSession?.logoutUrl ?? `${config.getBaseApiUrl()}/auth/logout`,
      {
        method: 'POST',
        credentials: 'include',
        ...(cookieSession ? { redirect: 'error' as const } : {}),
        headers,
      }
    );
    if (cookieSession && !response.ok && response.status !== 401) {
      throw new Error('Could not sign out. Try again.');
    }
  } catch {
    if (cookieSession) {
      signingOut = false;
      authStore.update((state) => ({ ...state, sessionGeneration: ++sessionGeneration }));
      throw new Error('Could not sign out. Try again.');
    }
    // Ignore errors during logout
  }
  cookieSessionRevision++;
  signingOut = false;
  accessToken = null;
  tokenExpiresAt = null;
  knownSessionMarker = null;
  authStore.set({
    user: null,
    isAuthenticated: false,
    isLoading: false,
    requirePasswordChange: false,
    sessionGeneration,
    sessionStatus: 'anonymous',
    ...(cookieSession ? { signInUrl: cookieSession.signInUrl } : {}),
  });
}

/**
 * Clear local auth state without calling logout API
 * Used when refresh fails - no session exists to invalidate
 */
function clearLocalAuthState(
  sessionStatus: AuthState['sessionStatus'] = authStore.get().isAuthenticated
    ? 'expired'
    : 'anonymous'
): void {
  accessToken = null;
  tokenExpiresAt = null;
  knownSessionMarker = null;
  // Reset to initial state but with isLoading: false (auth check complete)
  authStore.set({
    user: null,
    isAuthenticated: false,
    isLoading: false,
    requirePasswordChange: false,
    sessionGeneration: ++sessionGeneration,
    sessionStatus,
    ...(cookieSession ? { signInUrl: cookieSession.signInUrl } : {}),
  });
}

/**
 * Refresh the in-memory access token using the HttpOnly refresh cookie.
 * The readable CSRF cookie is reflected in a request header; the refresh token
 * itself is never available to JavaScript.
 */
export type RefreshOutcome = 'authenticated' | 'rejected' | 'unavailable';

/** Statuses that mean "we could not reach the server", not "your session is over". */
function isTransientStatus(status: number): boolean {
  // 408 request timeout, 429 rate limited, 5xx server-side. A 401 or 403 is a verdict on the
  // credential and belongs in 'rejected'; anything else unexpected is treated as a verdict too,
  // because keeping a session alive on an answer we cannot read is the riskier default.
  return status === 408 || status === 429 || status >= 500;
}

/**
 * Records that the server could not be reached, without touching the session.
 *
 * The access token has already expired by the time this runs, so requests keep failing -- but the
 * user stays signed in, their tabs stay open, and the next attempt (tab wake, next 401) can
 * succeed without a re-login.
 */
function markSessionUnavailable(): void {
  authStore.update((state) => ({
    ...state,
    isLoading: false,
    sessionStatus: state.isAuthenticated ? 'unavailable' : state.sessionStatus,
  }));
}

function markCookieSessionUnavailable(): void {
  authStore.update((state) => ({
    ...state,
    isLoading: false,
    sessionStatus: 'unavailable',
    ...(cookieSession ? { signInUrl: cookieSession.signInUrl } : {}),
  }));
}

async function performTokenRefresh(revision: number): Promise<RefreshOutcome> {
  // Login sets the readable CSRF cookie alongside the HttpOnly refresh cookie, so its absence
  // means there is no session to resume. Asking anyway is a guaranteed 403 — the server
  // rejects a refresh with no CSRF header — which logged a console error on every cold load
  // and buried real 403s in the noise.
  const marker = getSessionMarker();
  const isCurrent = () =>
    revision === cookieSessionRevision &&
    !hasReplacedBrowserSession() &&
    getSessionMarker() === marker;
  const csrfHeader = getCsrfHeader();
  if (Object.keys(csrfHeader).length === 0) {
    // Retrying will not produce a cookie. This is "there is no session", not "cannot reach it".
    clearLocalAuthState();
    return 'rejected';
  }

  try {
    const response = await fetch(`${config.getBaseApiUrl()}/auth/refresh`, {
      method: 'POST',
      headers: csrfHeader,
      credentials: 'include',
    });
    if (!isCurrent()) return 'rejected';

    if (!response.ok) {
      if (isTransientStatus(response.status)) {
        markSessionUnavailable();
        return 'unavailable';
      }

      clearLocalAuthState();
      return 'rejected';
    }

    const json = (await response.json()) as Record<string, unknown>;
    if (!isCurrent()) return 'rejected';

    // Handle both wrapped (ApiResponse) and direct response formats
    const data = (json.data || json.Data) as Record<string, unknown> | undefined;

    if (!data) {
      console.error('Refresh response:', json);
      clearLocalAuthState();
      return 'rejected';
    }

    // Handle both camelCase and PascalCase field names
    const accessTokenValue = (data.accessToken || data.AccessToken) as string | undefined;
    const expiresInValue = (data.expiresIn || data.ExpiresIn || 1800) as number;
    const userData = (data.user || data.User) as Record<string, unknown> | undefined;
    const requirePasswordChange = (data.requirePasswordChange ??
      data.RequirePasswordChange ??
      authStore.get().requirePasswordChange ??
      false) as boolean;

    if (!accessTokenValue) {
      console.error('Refresh response data:', data);
      clearLocalAuthState();
      return 'rejected';
    }

    // Update access token in memory
    accessToken = accessTokenValue;
    tokenExpiresAt = Date.now() + expiresInValue * 1000;

    // Update user if provided
    if (userData) {
      const user: User = {
        id: (userData.id as string) || (userData.Id as string) || '',
        username: (userData.username as string) || (userData.Username as string) || '',
        email: '', // Not provided in auth response
        displayName: (userData.displayName as string) || (userData.DisplayName as string) || '',
        tenantId: (userData.tenantId as string) || (userData.TenantId as string) || '',
        roles: (userData.roles as string[]) || (userData.Roles as string[]) || [],
        permissions: (userData.permissions as string[]) || (userData.Permissions as string[]) || [],
        createdAt: new Date().toISOString(),
        updatedAt: new Date().toISOString(),
      };

      if (
        !setAuthenticatedState({
          user,
          isAuthenticated: true,
          isLoading: false,
          requirePasswordChange,
          sessionStatus: 'active',
        })
      )
        return 'rejected';
    } else {
      // No user data but token is valid - just mark as not loading
      authStore.update((state) => ({
        ...state,
        isLoading: false,
        requirePasswordChange,
        sessionStatus: 'active',
      }));
    }

    return 'authenticated';
  } catch {
    if (!isCurrent()) return 'rejected';
    markSessionUnavailable();
    return 'unavailable';
  }
}

function browserUser(data: Record<string, unknown>): User | null {
  const user = (data.user ?? data.User) as Record<string, unknown> | undefined;
  const id = user?.id ?? user?.Id;
  const tenantId = user?.tenantId ?? user?.TenantId;
  if (!user || typeof id !== 'string' || !id || typeof tenantId !== 'string' || !tenantId) {
    return null;
  }
  return {
    id,
    tenantId,
    username: (user.username ?? user.Username ?? '') as string,
    email: '',
    displayName: (user.displayName ?? user.DisplayName ?? '') as string,
    roles: (user.roles ?? user.Roles ?? []) as string[],
    permissions: (user.permissions ?? user.Permissions ?? []) as string[],
    createdAt: new Date().toISOString(),
    updatedAt: new Date().toISOString(),
  };
}

async function completeCookieSession(
  response: Response,
  session: CookieSessionEndpoints,
  isCurrent: () => boolean
): Promise<RefreshOutcome> {
  const payload = await response.json().catch(() => ({}));
  if (!isCurrent()) return 'rejected';

  const data = (payload?.data ?? payload?.Data ?? {}) as Record<string, unknown>;
  if (response.status === 409 && payload?.errorCode === 'TENANT_SELECTION_REQUIRED') {
    const ids = data.tenantIds;
    if (Array.isArray(ids) && ids.length > 1 && ids.every((id) => typeof id === 'string')) {
      clearLocalAuthState();
      authStore.update((state) => ({ ...state, signInTenantIds: ids }));
      return 'rejected';
    }
  }

  const user = response.ok ? browserUser(data) : null;
  if (user) {
    accessToken = null;
    tokenExpiresAt = null;
    const established = setAuthenticatedState({
      user,
      isAuthenticated: true,
      isLoading: false,
      sessionStatus: 'active',
      signInUrl: session.signInUrl,
    });
    return established ? 'authenticated' : 'rejected';
  }
  if (isTransientStatus(response.status)) {
    markCookieSessionUnavailable();
    return 'unavailable';
  }

  clearLocalAuthState();
  return 'rejected';
}

async function refreshSession(): Promise<RefreshOutcome> {
  const revision = cookieSessionRevision;
  try {
    if (discoverCookieSession) {
      cookieSession = await discoverCookieSession();
      discoverCookieSession = undefined;
    }
    if (revision !== cookieSessionRevision || signingOut || hasReplacedBrowserSession())
      return 'rejected';
    if (!cookieSession) return performTokenRefresh(revision);

    const marker = getSessionMarker();
    const response = await fetch(cookieSession.sessionUrl, {
      credentials: 'include',
      redirect: 'error',
      cache: 'no-store',
    });
    return await completeCookieSession(
      response,
      cookieSession,
      () =>
        revision === cookieSessionRevision &&
        !hasReplacedBrowserSession() &&
        getSessionMarker() === marker
    );
  } catch {
    if (revision !== cookieSessionRevision) return 'rejected';
    markCookieSessionUnavailable();
    return 'unavailable';
  }
}

export async function selectCookieSessionTenant(tenantId: string): Promise<void> {
  const session = cookieSession;
  if (!session || !authStore.get().signInTenantIds?.includes(tenantId)) {
    throw new Error('Choose a tenant from the sign-in options.');
  }

  const revision = cookieSessionRevision;
  const marker = getSessionMarker();
  const isCurrent = () => revision === cookieSessionRevision && getSessionMarker() === marker;
  let response = await fetch(session.tenantUrl, {
    method: 'POST',
    credentials: 'include',
    redirect: 'error',
    headers: { 'Content-Type': 'application/json', ...(marker ? { 'X-CSRF-Token': marker } : {}) },
    body: JSON.stringify({ tenantId }),
  });
  if (response.status === 409) {
    const conflict = await response
      .clone()
      .json()
      .catch(() => ({}));
    if (conflict?.errorCode === 'TENANT_ALREADY_SELECTED' && isCurrent()) {
      response = await fetch(session.sessionUrl, {
        credentials: 'include',
        redirect: 'error',
        cache: 'no-store',
      });
    }
  }
  const outcome = await completeCookieSession(response, session, isCurrent);
  if (outcome !== 'authenticated') {
    throw new Error('Could not sign in to the selected tenant.');
  }
}

/** Coalesce every bootstrap, visibility and API-triggered refresh into one request. */
export function refreshToken(): Promise<RefreshOutcome> {
  if (!refreshPromise) {
    refreshPromise = refreshSession().finally(() => {
      refreshPromise = null;
    });
  }

  return refreshPromise;
}

/**
 * Subscribe to auth state changes
 */
export function subscribeAuth(
  listener: (state: AuthState, prevState: AuthState) => void
): () => void {
  return authStore.subscribe(listener);
}

/**
 * Clear require password change flag (after successful password change)
 */
export function clearRequirePasswordChange(): void {
  authStore.update((state) => ({
    ...state,
    requirePasswordChange: false,
  }));
}

/**
 * Change current user's password.
 * If access token is expired, refresh once and retry.
 */
export async function changePassword(currentPassword: string, newPassword: string): Promise<void> {
  if (cookieSession) throw new Error('Manage your password with your sign-in provider.');

  const doRequest = (): Promise<Response> => {
    if (hasReplacedBrowserSession()) throw new Error('Your sign-in changed in another tab.');
    const token = getAccessToken();
    return fetch(`${config.getBaseApiUrl()}/auth/change-password`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      credentials: 'include',
      body: JSON.stringify({ currentPassword, newPassword }),
    });
  };

  let response = await doRequest();

  if (response.status === 401) {
    if ((await refreshToken()) === 'authenticated') {
      response = await doRequest();
    }
  }

  if (!response.ok) {
    const data = await response.json().catch(() => ({}));
    const message = data.errorMessage || data.message || 'Failed to change password';
    throw new Error(message);
  }
}

/**
 * Update user profile
 */
export function updateUser(user: Partial<User>): void {
  authStore.update((state) => ({
    ...state,
    user: state.user ? { ...state.user, ...user } : null,
  }));
}

/**
 * Check if user has a specific permission
 */
export function hasPermission(permission: string): boolean {
  const { user } = authStore.get();
  return user?.permissions?.includes(permission) ?? false;
}

/**
 * Check if user has a specific role
 */
export function hasRole(role: string): boolean {
  const { user } = authStore.get();
  return user?.roles?.includes(role) ?? false;
}

// Export the store for direct access in Svelte components
export { authStore };
