/**
 * Global Error Handler
 * Captures uncaught errors and unhandled promise rejections
 * and reports them to the problems store for display in Bottom Panel
 */

import { problems } from '../stores/panel-content.store';
import { panel } from '../stores/panel.store';

/** What the handler sends to an edition's error reporting. */
export interface ErrorReport {
  errorType: string;
  message: string;
  stack?: string;
  component?: string;
}

let reporter: ((report: ErrorReport) => void) | undefined;

/**
 * Sends uncaught errors to the edition's error reporting as well as to the Problems panel. The
 * edition sets it once, before the app mounts; without it errors stay in the browser.
 */
export function setErrorReporter(next: ((report: ErrorReport) => void) | undefined): void {
  reporter = next;
}

export interface ErrorHandlerOptions {
  /** Whether to also log to console (default: true) */
  logToConsole?: boolean;
  /** Whether to show panel on error (default: false) */
  showPanelOnError?: boolean;
}

let isInitialized = false;
let options: ErrorHandlerOptions = {
  logToConsole: true,
  showPanelOnError: false,
};

/**
 * Format error stack trace for display
 */
function formatStack(stack?: string): { file?: string; line?: number; column?: number } {
  if (!stack) return {};

  // Try to extract file, line, column from stack trace
  // Format: "at functionName (file:line:column)" or "at file:line:column"
  const match = stack.match(/at\s+(?:.*?\s+\()?(.+?):(\d+):(\d+)\)?/);
  if (match) {
    return {
      file: match[1]!,
      line: parseInt(match[2]!, 10),
      column: parseInt(match[3]!, 10),
    };
  }
  return {};
}

/**
 * Handle uncaught errors
 */
function handleError(event: ErrorEvent): void {
  const { file, line, column } = formatStack(event.error?.stack);

  problems.addProblem({
    severity: 'error',
    type: 'runtime',
    message: event.message || 'Unknown error',
    source: 'Runtime',
    file: file || event.filename,
    line: line || event.lineno,
    column: column || event.colno,
    code: event.error?.name || 'UNCAUGHT_ERROR',
    stack: event.error?.stack,
  });

  if (options.logToConsole) {
    console.error('[ErrorHandler] Uncaught error:', event.error || event.message);
  }

  if (options.showPanelOnError) {
    panel.show();
    panel.setActiveTab('problems');
  }

  reporter?.({
    errorType: event.error?.name || 'UNCAUGHT_ERROR',
    message: event.message || 'Unknown error',
    stack: event.error?.stack,
    component: file || event.filename,
  });
}

/**
 * Handle unhandled promise rejections
 */
function handleUnhandledRejection(event: PromiseRejectionEvent): void {
  const error = event.reason;
  const message = error instanceof Error ? error.message : String(error);
  const stack = error instanceof Error ? error.stack : undefined;
  const { file, line, column } = error instanceof Error ? formatStack(error.stack) : {};

  problems.addProblem({
    severity: 'error',
    type: 'runtime',
    message: `Unhandled Promise Rejection: ${message}`,
    source: 'Runtime',
    file,
    line,
    column,
    code: error instanceof Error ? error.name : 'UNHANDLED_REJECTION',
    stack,
  });

  if (options.logToConsole) {
    console.error('[ErrorHandler] Unhandled rejection:', error);
  }

  if (options.showPanelOnError) {
    panel.show();
    panel.setActiveTab('problems');
  }

  reporter?.({
    errorType: error instanceof Error ? error.name : 'UNHANDLED_REJECTION',
    message,
    stack,
    component: file,
  });
}

/**
 * Initialize global error handler
 */
export function initErrorHandler(opts?: ErrorHandlerOptions): void {
  if (isInitialized) {
    console.warn('[ErrorHandler] Already initialized');
    return;
  }

  options = { ...options, ...opts };

  window.addEventListener('error', handleError);
  window.addEventListener('unhandledrejection', handleUnhandledRejection);

  isInitialized = true;

  if (options.logToConsole) {
    console.info('[ErrorHandler] Global error handler initialized');
  }
}

/**
 * Cleanup global error handler
 */
export function destroyErrorHandler(): void {
  if (!isInitialized) return;

  window.removeEventListener('error', handleError);
  window.removeEventListener('unhandledrejection', handleUnhandledRejection);

  isInitialized = false;
}

/**
 * Manually report an error to the problems panel
 */
export function reportError(
  message: string,
  opts?: {
    source?: string;
    file?: string;
    line?: number;
    column?: number;
    code?: string;
  }
): void {
  problems.addProblem({
    severity: 'error',
    message,
    source: opts?.source || 'Application',
    file: opts?.file,
    line: opts?.line,
    column: opts?.column,
    code: opts?.code,
  });
}

/**
 * Manually report a warning to the problems panel
 */
export function reportWarning(
  message: string,
  opts?: {
    source?: string;
    file?: string;
    line?: number;
    column?: number;
    code?: string;
  }
): void {
  problems.addProblem({
    severity: 'warning',
    message,
    source: opts?.source || 'Application',
    file: opts?.file,
    line: opts?.line,
    column: opts?.column,
    code: opts?.code,
  });
}

/**
 * Manually report an info message to the problems panel
 */
export function reportInfo(
  message: string,
  opts?: {
    source?: string;
    code?: string;
  }
): void {
  problems.addProblem({
    severity: 'info',
    message,
    source: opts?.source || 'Application',
    code: opts?.code,
  });
}

/**
 * Open problems panel and show problems tab
 */
export function showProblemsPanel(): void {
  panel.show();
  panel.setActiveTab('problems');
}

/**
 * Open output panel and show output tab
 */
export function showOutputPanel(): void {
  panel.show();
  panel.setActiveTab('output');
}
