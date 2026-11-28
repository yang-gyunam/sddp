// @sddp/shell - Utility Exports

export * from './component-resolver';
export * from './editor-group.utils';
export * from './split-editor.utils';
export * from './tab-scroll.utils';
export * from './string.utils';
export * from './validation.utils';
export * from './datetime.utils';
export * from './number.utils';
export * from './tab-messenger.utils';
export * from './drag-drop.utils';
export * from './error-handler';
export { initVisibilitySync, destroyVisibilitySync } from './visibility-sync';
export type { VisibilitySyncOptions } from './visibility-sync';
export {
  startPollingFallback,
  stopPollingFallback,
  destroyPollingFallback,
  getConnectionMode,
} from './signalr-polling-fallback';
export type { PollingFallbackOptions, ConnectionMode } from './signalr-polling-fallback';
export * from './avatar.utils';
export * from './markdown.utils';
