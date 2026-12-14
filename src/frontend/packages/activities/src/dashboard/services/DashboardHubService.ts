/**
 * DashboardHubService - SignalR Client for Dashboard
 * Handles real-time dashboard updates (statistics, activities)
 */

import * as signalR from '@microsoft/signalr';
import { config } from '@sddp/shell/core';
import { getBrowserSessionCsrfHeaders } from '@sddp/shell/auth/stores';
import { reportWarning, reportError, reportInfo, showProblemsPanel } from '@sddp/shell/utils';
import { problems } from '@sddp/shell/stores';

// ============================================
// Types
// ============================================

export interface SpecStatusChangedPayload {
  deliveryId?: string | null;
  specId: string;
  tenantId: string;
  projectId: string;
  fromStatus: string;
  toStatus: string;
  actorId: string;
  reason?: string;
  timestamp: string;
}

export interface NotificationPayload {
  id: string;
  type: string;
  title: string;
  message: string;
  isRead: boolean;
  entityType?: string;
  entityId?: string;
  actorName?: string;
  createdAt: string;
}

export interface DashboardHubCallbacks {
  onStatisticUpdated?: (payload: unknown) => void;
  onActivityUpdated?: (payload: unknown) => void;
  onSpecStatusChanged?: (payload: SpecStatusChangedPayload) => void;
  onNewNotification?: (payload: NotificationPayload) => void;
  onConnectionStateChange?: (connected: boolean) => void;
  onError?: (error: Error) => void;
  /** Called when reconnection is exhausted or the dashboard subscription cannot be restored. */
  onFinalDisconnect?: (error?: Error) => void;
}

// ============================================
// DashboardHubService
// ============================================

export class DashboardHubService {
  private connection: signalR.HubConnection | null = null;
  private readonly deliveredSpecTransitions = new Set<string>();
  private currentView: string | null = null;
  private currentProjectId: string | null = null;
  private callbacks: DashboardHubCallbacks = {};
  private maxReconnectAttempts = 5;
  private isConnecting = false;

  /**
   * Get the hub URL
   */
  private getHubUrl(): string {
    const baseUrl = config.get('apiUrl').replace(/\/$/, '');
    return `${baseUrl}/hubs/dashboard`;
  }

  /**
   * Build the SignalR connection
   */
  private buildConnection(): signalR.HubConnection {
    return new signalR.HubConnectionBuilder()
      .withUrl(this.getHubUrl(), {
        // Hub auth uses HttpOnly cookie set by auth endpoints.
        withCredentials: true,
        headers: getBrowserSessionCsrfHeaders(),
      })
      .withAutomaticReconnect({
        nextRetryDelayInMilliseconds: (retryContext: signalR.RetryContext): number | null => {
          if (retryContext.previousRetryCount >= this.maxReconnectAttempts) {
            return null;
          }
          return Math.min(1000 * Math.pow(2, retryContext.previousRetryCount), 30000);
        },
      })
      .configureLogging(config.isDebugEnabled() ? signalR.LogLevel.Debug : signalR.LogLevel.Warning)
      .build();
  }

  /**
   * Setup event handlers for the connection
   */
  private setupEventHandlers(): void {
    if (!this.connection) return;

    this.connection.on('StatisticUpdated', (payload: unknown) => {
      this.callbacks.onStatisticUpdated?.(payload);
    });

    this.connection.on('ActivityUpdated', (payload: unknown) => {
      this.callbacks.onActivityUpdated?.(payload);
    });

    this.connection.on('SpecStatusChanged', (payload: SpecStatusChangedPayload) => {
      if (!this.callbacks.onSpecStatusChanged) return;
      if (payload.deliveryId) {
        if (this.deliveredSpecTransitions.has(payload.deliveryId)) return;
        this.deliveredSpecTransitions.add(payload.deliveryId);
      }
      this.callbacks.onSpecStatusChanged(payload);
    });

    this.connection.on('NewNotification', (payload: NotificationPayload) => {
      this.callbacks.onNewNotification?.(payload);
    });

    this.connection.onreconnecting((_error: Error | undefined) => {
      this.callbacks.onConnectionStateChange?.(false);

      // Report to problems panel
      problems.clearBySource('SignalR');
      reportWarning('Connection lost - reconnecting...', {
        source: 'SignalR',
        code: 'SIGNALR_RECONNECTING',
      });
      showProblemsPanel();
    });

    const connection = this.connection;
    connection.onreconnected(async () => {
      if (this.connection !== connection) return;
      if (this.currentView) {
        try {
          await this.subscribeDashboard(this.currentView, this.currentProjectId ?? undefined);
        } catch (error) {
          if (this.connection !== connection) return;
          this.callbacks.onFinalDisconnect?.(
            error instanceof Error ? error : new Error('Dashboard subscription failed')
          );
          return;
        }
      }
      if (this.connection !== connection) return;
      this.callbacks.onConnectionStateChange?.(true);
      problems.clearBySource('SignalR');
      reportInfo('Connection restored.', { source: 'SignalR', code: 'SIGNALR_RECONNECTED' });
    });

    this.connection.onclose((error: Error | undefined) => {
      this.callbacks.onConnectionStateChange?.(false);

      if (error) {
        this.callbacks.onError?.(error);

        // Report to problems panel
        problems.clearBySource('SignalR');
        reportError(`Server connection closed: ${error.message}`, {
          source: 'SignalR',
          code: 'SIGNALR_CLOSED',
        });
        showProblemsPanel();
      }

      // Signal that all reconnect attempts are exhausted
      this.callbacks.onFinalDisconnect?.(error);
    });
  }

  /**
   * Set callbacks for hub events
   */
  setCallbacks(callbacks: DashboardHubCallbacks): void {
    this.callbacks = { ...this.callbacks, ...callbacks };
  }

  /**
   * Connect to the SignalR hub
   */
  async connect(): Promise<void> {
    if (
      this.connection?.state === signalR.HubConnectionState.Connected ||
      this.connection?.state === signalR.HubConnectionState.Connecting ||
      this.connection?.state === signalR.HubConnectionState.Reconnecting
    ) {
      return;
    }

    if (this.isConnecting) {
      return;
    }

    this.isConnecting = true;

    try {
      if (!this.connection || this.connection.state === signalR.HubConnectionState.Disconnected) {
        this.connection = this.buildConnection();
        this.setupEventHandlers();
      }

      await this.connection.start();
      this.callbacks.onConnectionStateChange?.(true);
    } catch (error) {
      const err = error instanceof Error ? error : new Error('Connection failed');
      this.callbacks.onError?.(err);
      throw err;
    } finally {
      this.isConnecting = false;
    }
  }

  /**
   * Disconnect from the SignalR hub
   */
  async disconnect(): Promise<void> {
    this.deliveredSpecTransitions.clear();
    if (this.currentView) {
      await this.unsubscribeDashboard().catch(() => {
        // Ignore errors when unsubscribing during disconnect
      });
    }

    if (this.connection) {
      await this.connection.stop();
      this.connection = null;
    }

    this.currentView = null;
    this.currentProjectId = null;
  }

  /**
   * Subscribe to a dashboard view
   */
  async subscribeDashboard(view: string, projectId?: string): Promise<void> {
    if (!this.connection || this.connection.state !== signalR.HubConnectionState.Connected) {
      throw new Error('Not connected to hub');
    }

    // Unsubscribe from current if different
    if (
      this.currentView &&
      (this.currentView !== view || this.currentProjectId !== (projectId ?? null))
    ) {
      await this.unsubscribeDashboard();
    }

    await this.connection.invoke('SubscribeDashboard', view, projectId ?? null);
    this.currentView = view;
    this.currentProjectId = projectId ?? null;
  }

  /**
   * Unsubscribe from the current dashboard view
   */
  async unsubscribeDashboard(): Promise<void> {
    if (!this.connection || this.connection.state !== signalR.HubConnectionState.Connected) {
      return;
    }

    if (this.currentView) {
      await this.connection.invoke(
        'UnsubscribeDashboard',
        this.currentView,
        this.currentProjectId ?? null
      );
      this.currentView = null;
      this.currentProjectId = null;
    }
  }

  /**
   * Get current connection state
   */
  getConnectionState(): signalR.HubConnectionState {
    return this.connection?.state ?? signalR.HubConnectionState.Disconnected;
  }

  /**
   * Check if connected
   */
  isConnected(): boolean {
    return this.connection?.state === signalR.HubConnectionState.Connected;
  }
}

// ============================================
// Singleton
// ============================================

let hubServiceInstance: DashboardHubService | null = null;

/**
 * Get the singleton DashboardHubService instance
 */
export function getDashboardHubService(): DashboardHubService {
  if (!hubServiceInstance) {
    hubServiceInstance = new DashboardHubService();
  }
  return hubServiceInstance;
}

/**
 * Reset the singleton instance (for testing)
 */
export function resetDashboardHubService(): void {
  if (hubServiceInstance) {
    hubServiceInstance.disconnect().catch(() => {
      // Ignore errors during reset
    });
  }
  hubServiceInstance = null;
}
