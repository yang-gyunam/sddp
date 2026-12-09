/**
 * Shared API infrastructure for all activity services.
 * Provides authenticated fetch helper and common types.
 */

import { config } from '@sddp/shell/core';
import {
  getAuthState,
  getSessionHeaders,
  refreshToken,
  type RefreshOutcome,
} from '@sddp/shell/auth/stores';

// ============================================
// Types
// ============================================

export interface ApiResponse<T> {
  success: boolean;
  data: T;
  message?: string;
  errorCode?: string;
  errorMessage?: string;
  errors?: Record<string, string[]>;
}

export interface FetchOptions {
  signal?: AbortSignal;
  method?: string;
  body?: unknown;
  /** Additional request headers such as If-Match. Auth and scope headers cannot be overridden. */
  headers?: Record<string, string>;
  /** Multipart upload body. When set, Content-Type is left to the browser (boundary) and `body` is ignored. */
  formData?: FormData;
  /** Optional: If not provided, will be auto-resolved from auth state */
  tenantId?: string;
  projectId?: string;
  /** Optional synchronous scope/actor check before dispatch and session recovery. */
  beforeDispatch?: () => void;
}

// ============================================
// Error Classes
// ============================================

/** Thrown when the server returns 403 Forbidden */
export class AccessDeniedError extends Error {
  constructor(message: string = 'Access denied') {
    super(message);
    this.name = 'AccessDeniedError';
  }
}

/** Thrown when the server rejected the refresh credential: the session really is over. */
export class AuthExpiredError extends Error {
  constructor(message: string = 'Session expired') {
    super(message);
    this.name = 'AuthExpiredError';
  }
}

export class AuthUnavailableError extends Error {
  constructor(message: string = 'Cannot reach the server. Your session is still open.') {
    super(message);
    this.name = 'AuthUnavailableError';
  }
}

/** Structured non-authentication API failure with the server error contract attached. */
export class ApiRequestError extends Error {
  constructor(
    message: string,
    public readonly status: number,
    public readonly errorCode?: string,
    public readonly details?: Record<string, unknown>
  ) {
    super(message);
    this.name = 'ApiRequestError';
  }
}

export function isApiAccessFailure(error: unknown): boolean {
  return (
    error instanceof AccessDeniedError ||
    error instanceof AuthExpiredError ||
    (error instanceof ApiRequestError && error.status === 401)
  );
}

function tryRefreshToken(options: FetchOptions): Promise<RefreshOutcome> {
  options.beforeDispatch?.();
  return refreshToken();
}

/** Turns a non-success outcome into the error that says which of the two things happened. */
function refreshFailure(outcome: RefreshOutcome): Error {
  return outcome === 'unavailable'
    ? new AuthUnavailableError()
    : new AuthExpiredError('Session expired. Please log in again.');
}

// ============================================
// Helper Functions
// ============================================

/**
 * Execute a fetch request with the given headers.
 * Extracted to allow retry after refreshing the session.
 */
function doFetch(
  endpoint: string,
  method: string,
  headers: Record<string, string>,
  body: unknown | undefined,
  formData?: FormData,
  signal?: AbortSignal
): Promise<Response> {
  return fetch(`${config.getBaseApiUrl()}${endpoint}`, {
    method,
    headers,
    credentials: 'include',
    signal,
    body: formData ?? (body !== undefined ? JSON.stringify(body) : undefined),
  });
}

/**
 * Build request headers with current session and tenant context.
 */
function buildHeaders(
  options: FetchOptions,
  sessionHeaders: Record<string, string>
): Record<string, string> {
  const tenantId = options.tenantId || getAuthState().user?.tenantId || '';
  if (!tenantId) {
    throw new Error('No tenant ID available');
  }

  const protectedHeaders = ['authorization', 'x-csrf-token', 'x-tenant-id', 'x-project-id'];
  const extraHeaders = Object.entries(options.headers ?? {}).filter(
    ([name]) => !protectedHeaders.includes(name.toLowerCase())
  );
  const headers: Record<string, string> = {
    ...Object.fromEntries(extraHeaders),
    ...sessionHeaders,
    'X-Tenant-Id': tenantId,
  };

  // For multipart uploads the browser must set Content-Type (with boundary) itself
  if (!options.formData) {
    headers['Content-Type'] = 'application/json';
  }

  if (options.projectId) {
    headers['X-Project-Id'] = options.projectId;
  }

  return headers;
}

async function dispatchAuthenticated(endpoint: string, options: FetchOptions): Promise<Response> {
  const { method = 'GET', body, formData, signal } = options;
  let sessionHeaders = getSessionHeaders(method);

  if (!sessionHeaders) {
    const outcome = await tryRefreshToken(options);
    if (outcome !== 'authenticated') {
      throw refreshFailure(outcome);
    }

    sessionHeaders = getSessionHeaders(method);
    if (!sessionHeaders) {
      throw new AuthExpiredError('Could not establish an authenticated session.');
    }
  }

  options.beforeDispatch?.();
  return doFetch(endpoint, method, buildHeaders(options, sessionHeaders), body, formData, signal);
}

function bindMutationSession(options: FetchOptions, method: string): FetchOptions {
  if (['GET', 'HEAD', 'OPTIONS', 'TRACE'].includes(method.toUpperCase())) return options;

  const { user, sessionGeneration } = getAuthState();
  return {
    ...options,
    beforeDispatch() {
      options.beforeDispatch?.();
      const current = getAuthState();
      if (
        current.sessionGeneration !== sessionGeneration ||
        current.user?.id !== user?.id ||
        current.user?.tenantId !== user?.tenantId
      ) {
        throw new AuthExpiredError('Your sign-in changed. Start the request again.');
      }
    },
  };
}

/**
 * Parse error response body safely.
 */
async function parseErrorResponse(response: Response): Promise<{
  errorMessage?: string;
  message?: string;
  errorCode?: string;
  details?: Record<string, unknown>;
}> {
  return response.json().catch(() => ({
    errorMessage: `Request failed: ${response.status}`,
  }));
}

/**
 * Make an authenticated API request.
 * Automatically includes session, tenant and project context headers.
 * If tenantId is omitted, it will be auto-resolved from auth state.
 * If projectId is omitted, X-Project-Id header is not sent (global query).
 *
 * On 401 Unauthorized: refreshes the session and retries once.
 * If refresh fails, throws AuthExpiredError and clears auth state.
 */
export async function fetchWithAuth<T>(endpoint: string, options: FetchOptions = {}): Promise<T> {
  const request = bindMutationSession(options, options.method ?? 'GET');
  const response = await dispatchAuthenticated(endpoint, request);

  // 401 Unauthorized → refresh the session and retry once
  if (response.status === 401) {
    const outcome = await tryRefreshToken(request);
    if (outcome === 'authenticated') {
      return handleResponse<T>(await dispatchAuthenticated(endpoint, request));
    }
    throw refreshFailure(outcome);
  }

  return handleResponse<T>(response);
}

/**
 * Handle response: check status, parse JSON, unwrap ApiResponse.
 */
async function handleResponse<T>(response: Response): Promise<T> {
  if (!response.ok) {
    const error = await parseErrorResponse(response);

    if (response.status === 403) {
      throw new AccessDeniedError(error.errorMessage || error.message || 'Access denied');
    }

    throw new ApiRequestError(
      error.errorMessage || error.message || `Request failed: ${response.status}`,
      response.status,
      error.errorCode,
      error.details
    );
  }

  if (response.status === 204 || response.status === 205) {
    return undefined as T;
  }

  const responseText = await response.text();
  if (!responseText.trim()) {
    return undefined as T;
  }

  let json: ApiResponse<T>;
  try {
    json = JSON.parse(responseText) as ApiResponse<T>;
  } catch {
    throw new Error(`Invalid JSON response: ${response.status}`);
  }

  if (!json.success && (json.errorMessage || json.message)) {
    throw new Error(json.errorMessage || json.message);
  }

  return json.data;
}
