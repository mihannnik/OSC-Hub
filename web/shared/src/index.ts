export type ModuleDescriptor = {
  id: string;
  displayName: string;
  route: string;
  trust: string;
  state: string;
  stateReasonKey?: string;
  debugDetail?: string;
  version?: string;
  sha256?: string;
  missingDependencies: { moduleId: string; displayName: string; reasonKey: string }[];
  optionalDependencies: { moduleId: string; displayName: string; isAvailable: boolean }[];
  authRequired: boolean;
};

export type ModuleOperationSnapshot = {
  locked: boolean;
  operationKind?: string | null;
  phase?: string | null;
  moduleId?: string | null;
  displayName?: string | null;
  progress: number;
  bytesDownloaded: number;
  bytesTotal: number;
  messageKey?: string | null;
  lastResult?: ModuleInstallResult | null;
  lastSdkResult?: SdkInstallResult | null;
};

export type SdkInfo = {
  hostVersion: string;
  sdkVersion?: string | null;
  sha256?: string | null;
  pendingVersion?: string | null;
  pendingSha256?: string | null;
  requiresRestart: boolean;
};

export type SdkInstallResult = {
  ok: boolean;
  action?: string | null;
  version?: string | null;
  requiresRestart?: boolean;
  error?: string | null;
};

export type ModuleInstallResult = {
  ok: boolean;
  action?: string | null;
  moduleId?: string | null;
  displayName?: string | null;
  version?: string | null;
  trust?: string | null;
  error?: string | null;
};

export type OscStatus = {
  listenPort: number;
  listener: { isListening: boolean; port: number; error?: string | null };
  sendHost: string;
  sendPort: number;
  sendPortInUse: boolean;
  vrc: {
    connected: boolean;
    lastReceivedUtc?: string | null;
    packetsReceived: number;
    liveCount: number;
  };
};

export function isModuleActive(state: string | number): boolean {
  return state === 'Active' || state === 0;
}

export function isModuleDisabled(state: string | number): boolean {
  return state === 'Disabled' || state === 7;
}

export function moduleStateHintKey(stateReasonKey?: string): string | null {
  if (!stateReasonKey) return null;
  const hints: Record<string, string> = {
    'module.trust.pending': 'module.hint.trust_pending',
    'module.inactive.missing_dependencies': 'module.hint.missing_dependencies',
    'module.inactive.auth_required': 'module.hint.auth_required',
    'module.inactive.vrcx_required': 'module.hint.vrcx_required',
    'module.unsupported_platform': 'module.hint.unsupported_platform',
    'module.load_error': 'module.hint.load_error',
    'module.sdk_update_required': 'module.hint.sdk_update_required',
    'module.blocked': 'module.hint.blocked',
    'module.inactive.disabled': 'module.hint.disabled'
  };
  return hints[stateReasonKey] ?? null;
}

export async function fetchModules(): Promise<ModuleDescriptor[]> {
  const res = await fetch('/api/hub/modules');
  return res.json();
}

export async function fetchOscStatus(): Promise<OscStatus> {
  const res = await fetch('/api/hub/osc/status');
  if (!res.ok) throw new Error(res.statusText);
  return res.json();
}

export async function shutdownHub(): Promise<void> {
  const res = await fetch('/api/hub/shutdown', { method: 'POST' });
  if (!res.ok) throw new Error(res.statusText);
}

export async function approveModule(id: string) {
  await fetch(`/api/hub/trust/approve?moduleId=${encodeURIComponent(id)}`, { method: 'POST' });
}

export async function reloadAllModules(): Promise<void> {
  const res = await fetch('/api/hub/modules/reload', { method: 'POST' });
  if (!res.ok) throw new Error(res.statusText);
}

export async function unloadAllModules(): Promise<{ modulesDirectory: string }> {
  const res = await fetch('/api/hub/modules/unload', { method: 'POST' });
  if (!res.ok) throw new Error(res.statusText);
  return res.json();
}

export async function reloadModule(id: string): Promise<void> {
  const res = await fetch(`/api/hub/modules/${encodeURIComponent(id)}/reload`, { method: 'POST' });
  if (!res.ok) throw new Error(res.statusText);
}

export async function deactivateModule(id: string): Promise<void> {
  const res = await fetch(`/api/hub/modules/${encodeURIComponent(id)}/deactivate`, { method: 'POST' });
  if (!res.ok) throw new Error(res.statusText);
}

export async function activateModule(id: string): Promise<void> {
  const res = await fetch(`/api/hub/modules/${encodeURIComponent(id)}/activate`, { method: 'POST' });
  if (!res.ok) throw new Error(res.statusText);
}

export async function fetchModuleOperations(): Promise<ModuleOperationSnapshot> {
  const res = await fetch('/api/hub/modules/operations');
  if (!res.ok) throw new Error(res.statusText);
  return res.json();
}

export async function fetchSdkInfo(): Promise<SdkInfo> {
  const res = await fetch('/api/hub/sdk/info');
  if (!res.ok) throw new Error(res.statusText);
  return res.json();
}

export async function installSdk(url: string, sha256: string): Promise<SdkInstallResult> {
  const res = await fetch('/api/hub/sdk/install', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ url, sha256 })
  });
  const body = await res.json();
  if (!res.ok && res.status !== 409) throw new Error(body.error ?? res.statusText);
  return body;
}

export async function restartHubForSdk(): Promise<void> {
  const res = await fetch('/api/hub/sdk/restart', { method: 'POST' });
  if (!res.ok) throw new Error(res.statusText);
}

export async function fetchModuleInfo(moduleId: string) {
  const res = await fetch(`/api/hub/modules/${encodeURIComponent(moduleId)}/info`);
  if (!res.ok) throw new Error(res.statusText);
  return res.json();
}

export { initVanillaI18n, t, applyDom, getCulture } from './i18n-vanilla';

export async function setCulture(culture: string) {
  await fetch('/api/hub/settings/culture', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ culture })
  });
}
