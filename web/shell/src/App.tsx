import { useCallback, useEffect, useState } from 'react';
import { HubConnectionBuilder } from '@microsoft/signalr';
import { useTranslation } from 'react-i18next';

import {
  approveModule,
  activateModule,
  deactivateModule,
  fetchModules,
  fetchModuleOperations,
  fetchOscStatus,
  fetchSdkInfo,
  isModuleActive,
  isModuleDisabled,
  moduleStateHintKey,
  reloadAllModules,
  reloadModule,
  restartHubForSdk,
  unloadAllModules,
  setCulture,
  shutdownHub,
  type ModuleDescriptor,
  type ModuleInstallResult,
  type ModuleOperationSnapshot,
  type OscStatus,
  type SdkInfo,
  type SdkInstallResult
} from '@osc-hub/shared/src/index';

function formatBytes(value: number): string {
  if (value <= 0) return '0 B';
  const units = ['B', 'KB', 'MB', 'GB'];
  const i = Math.min(Math.floor(Math.log(value) / Math.log(1024)), units.length - 1);
  const size = value / 1024 ** i;
  return `${size < 10 && i > 0 ? size.toFixed(1) : Math.round(size)} ${units[i]}`;
}

function sdkNoticeKey(result: SdkInstallResult): string {
  if (!result.ok) {
    if (result.error === 'busy') return 'sdk.install.result.busy';
    if (result.error === 'host_version_too_old') return 'sdk.install.error.host_version_too_old';
    return 'sdk.install.result.failed';
  }
  if (result.action === 'updated') return 'sdk.install.result.updated';
  if (result.action === 'already_installed') return 'sdk.install.result.already_installed';
  return 'sdk.install.result.installed';
}

function installNoticeKey(result: ModuleInstallResult): string {
  if (!result.ok) {
    if (result.error === 'busy') return 'install.result.busy';
    if (result.error === 'expected_hash_mismatch') return 'install.error.expected_hash_mismatch';
    if (result.error === 'download_failed') return 'install.error.download_failed';
    if (result.error === 'invalid_package') return 'install.error.invalid_package';
    return 'install.result.failed';
  }
  if (result.error === 'trust_pending') return 'install.result.trust_pending';
  if (result.action === 'updated') return 'install.result.updated';
  if (result.action === 'already_installed') return 'install.result.already_installed';
  return 'install.result.installed';
}

export default function App() {
  const { t, i18n } = useTranslation();

  const [modules, setModules] = useState<ModuleDescriptor[]>([]);
  const [oscStatus, setOscStatus] = useState<OscStatus | null>(null);
  const [modal, setModal] = useState<ModuleDescriptor | null>(null);
  const [reloading, setReloading] = useState(false);
  const [shuttingDown, setShuttingDown] = useState(false);
  const [reloadError, setReloadError] = useState('');
  const [moduleNotice, setModuleNotice] = useState('');
  const [sdkInfo, setSdkInfo] = useState<SdkInfo | null>(null);
  const [sdkNotice, setSdkNotice] = useState('');
  const [sdkRestarting, setSdkRestarting] = useState(false);
  const [operations, setOperations] = useState<ModuleOperationSnapshot | null>(null);
  const [culture, setCultureState] = useState(() => localStorage.getItem('culture') || i18n.language || 'ru');

  const operationsLocked = operations?.locked === true;
  const sdkOperationLocked = operationsLocked && operations?.operationKind === 'sdk';
  const actionsDisabled = reloading || shuttingDown || operationsLocked;

  const load = () => fetchModules().then(setModules);
  const loadSdk = () => fetchSdkInfo().then(setSdkInfo).catch(() => setSdkInfo(null));
  const loadOsc = () => fetchOscStatus().then(setOscStatus).catch(() => setOscStatus(null));
  const loadOperations = useCallback(() =>
    fetchModuleOperations().then(setOperations).catch(() => {}), []);

  const showInstallResult = useCallback((result: ModuleInstallResult) => {
    const name = result.displayName || result.moduleId || '';
    setModuleNotice(t(installNoticeKey(result), { name }));
    load();
  }, [t]);

  const showSdkResult = useCallback((result: SdkInstallResult) => {
    const version = result.version || sdkInfo?.pendingVersion || '';
    setSdkNotice(t(sdkNoticeKey(result), { version }));
    loadSdk();
  }, [t, sdkInfo?.pendingVersion]);

  useEffect(() => {
    load();
    loadSdk();
    loadOsc();
    loadOperations();

    const modulesId = setInterval(load, 5000);
    const sdkId = setInterval(loadSdk, 5000);
    const oscId = setInterval(loadOsc, 3000);
    const opsId = setInterval(loadOperations, 300);

    return () => {
      clearInterval(modulesId);
      clearInterval(sdkId);
      clearInterval(oscId);
      clearInterval(opsId);
    };
  }, [loadOperations]);

  useEffect(() => {
    const params = new URLSearchParams(window.location.search);
    const installResult = params.get('installResult');
    const moduleId = params.get('moduleId');
    const error = params.get('error');
    if (installResult || error) {
      showInstallResult({
        ok: installResult !== 'failed' && installResult !== 'busy',
        action: installResult ?? undefined,
        moduleId: moduleId ?? undefined,
        error: error ?? (installResult === 'busy' ? 'busy' : undefined)
      });

      params.delete('installResult');
      params.delete('moduleId');
      params.delete('error');
    }

    const sdkResult = params.get('sdkResult');
    const sdkVersion = params.get('sdkVersion');
    const sdkError = params.get('sdkError');
    if (sdkResult || sdkError) {
      showSdkResult({
        ok: sdkResult !== 'failed' && sdkResult !== 'busy',
        action: sdkResult === 'failed' ? null : sdkResult,
        version: sdkVersion ?? undefined,
        error: sdkError ?? (sdkResult === 'failed' ? 'install_failed' : sdkResult === 'busy' ? 'busy' : undefined)
      });

      params.delete('sdkResult');
      params.delete('sdkVersion');
      params.delete('sdkError');
    }

    if (installResult || error || sdkResult || sdkError) {
      const next = `${window.location.pathname}${params.toString() ? `?${params}` : ''}`;
      window.history.replaceState({}, '', next);
    }
  }, [showInstallResult, showSdkResult]);

  useEffect(() => {
    const connection = new HubConnectionBuilder()
      .withUrl('/hubs/events')
      .withAutomaticReconnect()
      .build();

    connection.on('ModulesChanged', () => load());
    connection.on('ModuleOperationProgress', (snap: ModuleOperationSnapshot) => setOperations(snap));
    connection.on('ModuleOperationStarted', (snap: ModuleOperationSnapshot) => setOperations(snap));
    connection.on('ModuleOperationFinished', (result: ModuleInstallResult) => {
      loadOperations();
      showInstallResult(result);
    });
    connection.on('SdkOperationProgress', (snap: ModuleOperationSnapshot) => setOperations(snap));
    connection.on('SdkOperationStarted', (snap: ModuleOperationSnapshot) => setOperations(snap));
    connection.on('SdkOperationFinished', (result: SdkInstallResult) => {
      loadOperations();
      showSdkResult(result);
    });

    connection.start().catch(() => {});

    return () => {
      connection.stop();
    };
  }, [loadOperations, showInstallResult, showSdkResult]);

  const onCulture = async (value: string) => {
    localStorage.setItem('culture', value);
    setCultureState(value);
    await setCulture(value);
    await i18n.changeLanguage(value);
  };

  const onReloadAll = async () => {
    setReloadError('');
    setModuleNotice('');
    setReloading(true);
    try {
      await reloadAllModules();
      await load();
    } catch {
      setReloadError(t('modules.reload_failed'));
    } finally {
      setReloading(false);
    }
  };

  const onUnloadAll = async () => {
    if (!window.confirm(t('modules.unload_confirm')))
      return;

    setReloadError('');
    setModuleNotice('');
    setReloading(true);
    try {
      const result = await unloadAllModules();
      await load();
      setModuleNotice(t('modules.unload_done', { path: result.modulesDirectory }));
    } catch {
      setReloadError(t('modules.unload_failed'));
    } finally {
      setReloading(false);
    }
  };

  const onReloadOne = async (e: React.MouseEvent, id: string) => {
    e.stopPropagation();
    setReloadError('');
    setModuleNotice('');
    setReloading(true);
    try {
      await reloadModule(id);
      await load();
    } catch {
      setReloadError(t('modules.reload_failed'));
    } finally {
      setReloading(false);
    }
  };

  const onDeactivateOne = async (e: React.MouseEvent, id: string) => {
    e.stopPropagation();
    setReloadError('');
    setModuleNotice('');
    setReloading(true);
    try {
      await deactivateModule(id);
      await load();
    } catch {
      setReloadError(t('modules.deactivate_failed'));
    } finally {
      setReloading(false);
    }
  };

  const onActivateOne = async (e: React.MouseEvent, id: string) => {
    e.stopPropagation();
    setReloadError('');
    setModuleNotice('');
    setReloading(true);
    try {
      await activateModule(id);
      await load();
    } catch {
      setReloadError(t('modules.activate_failed'));
    } finally {
      setReloading(false);
    }
  };

  const onShutdown = async () => {
    if (!window.confirm(t('hub.shutdown_confirm')))
      return;

    setShuttingDown(true);
    try {
      await shutdownHub();
    } catch {
      setShuttingDown(false);
    }
  };

  const onSdkRestart = async () => {
    setSdkRestarting(true);
    try {
      await restartHubForSdk();
    } catch {
      setSdkNotice(t('sdk.install.result.failed'));
    } finally {
      setSdkRestarting(false);
    }
  };

  const openModule = (m: ModuleDescriptor) => {
    if (!isModuleActive(m.state)) {
      setModal(m);
      return;
    }
    window.location.href = m.route;
  };

  const hintKey = modal ? moduleStateHintKey(modal.stateReasonKey) : null;
  const listenOk = oscStatus?.listener.isListening === true;
  const vrcState = !listenOk ? 'no_listener' : oscStatus?.vrc.connected ? 'connected' : 'waiting';
  const phaseKey = operations?.messageKey ?? (operations?.phase ? `install.phase.${operations.phase}` : null);
  const sdkPhaseKey = operations?.messageKey ?? (operations?.phase ? `sdk.install.phase.${operations.phase}` : null);
  const showDeterminateProgress = operationsLocked && (operations?.bytesTotal ?? 0) > 0;

  return (
    <div className="page">
      <header className="header">
        <h1>{t('app.title')}</h1>
        <div className="header-actions">
          <button type="button" className="reload-all" disabled={actionsDisabled} onClick={onReloadAll}>
            {reloading ? t('modules.reloading') : t('modules.reload_all')}
          </button>
          <button type="button" className="unload-all" disabled={actionsDisabled} onClick={onUnloadAll}>
            {t('modules.unload_all')}
          </button>
          <button type="button" className="shutdown-btn" disabled={shuttingDown || operationsLocked} onClick={onShutdown}>
            {shuttingDown ? t('hub.shutting_down') : t('hub.shutdown')}
          </button>
          <label className="culture-select">
            <span className="culture-label">{t('culture.label')}</span>
            <select value={culture} onChange={e => onCulture(e.target.value)}>
              <option value="ru">{t('culture.ru')}</option>
              <option value="en">{t('culture.en')}</option>
            </select>
          </label>
        </div>
      </header>

      {operationsLocked && operations && !sdkOperationLocked && (
        <section className="install-overlay">
          <h2>{t('install.title', { name: operations.displayName || operations.moduleId || '…' })}</h2>
          <p className="install-phase">{phaseKey ? t(phaseKey) : ''}</p>
          {showDeterminateProgress ? (
            <>
              <progress className="install-progress" max={100} value={operations.progress} />
              <p className="install-bytes">
                {t('install.bytes', {
                  downloaded: formatBytes(operations.bytesDownloaded),
                  total: formatBytes(operations.bytesTotal)
                })}
                {' · '}
                {operations.progress}%
              </p>
            </>
          ) : (
            <div className="install-progress indeterminate" />
          )}
        </section>
      )}

      {sdkOperationLocked && operations && (
        <section className="install-overlay">
          <h2>{t('sdk.install.title')}</h2>
          <p className="install-phase">{sdkPhaseKey ? t(sdkPhaseKey) : ''}</p>
          {showDeterminateProgress ? (
            <>
              <progress className="install-progress" max={100} value={operations.progress} />
              <p className="install-bytes">
                {t('install.bytes', {
                  downloaded: formatBytes(operations.bytesDownloaded),
                  total: formatBytes(operations.bytesTotal)
                })}
                {' · '}
                {operations.progress}%
              </p>
            </>
          ) : (
            <div className="install-progress indeterminate" />
          )}
        </section>
      )}

      {sdkInfo?.requiresRestart && (
        <section className="sdk-restart-banner">
          <span className="badge warn">
            {t('sdk.pending_restart', { version: sdkInfo.pendingVersion || '…' })}
          </span>
          <button
            type="button"
            className="reload-all"
            disabled={sdkRestarting || operationsLocked}
            onClick={onSdkRestart}
          >
            {sdkRestarting ? t('sdk.restarting') : t('sdk.restart')}
          </button>
        </section>
      )}

      {oscStatus && (
        <section className="osc-status">
          <span className="osc-title">{t('osc.title')}</span>
          <span className={`osc-item ${listenOk ? 'ok' : 'err'}`}>
            <span className={`status-dot ${listenOk ? 'ok' : 'err'}`} />
            {listenOk
              ? t('osc.listen_ok', { port: oscStatus.listenPort })
              : t('osc.listen_fail', { port: oscStatus.listenPort })}
            {!listenOk && oscStatus.listener.error && (
              <span className="osc-detail">{oscStatus.listener.error}</span>
            )}
          </span>
          <span className={`osc-item ${vrcState === 'connected' ? 'ok' : vrcState === 'waiting' ? 'warn' : 'err'}`}>
            <span className={`status-dot ${vrcState === 'connected' ? 'ok' : vrcState === 'waiting' ? 'warn' : 'err'}`} />
            {t(vrcState === 'connected' ? 'osc.vrc_connected' : vrcState === 'waiting' ? 'osc.vrc_waiting' : 'osc.vrc_no_listener')}
            {oscStatus.vrc.packetsReceived > 0 && (
              <span className="osc-detail">
                {t('osc.vrc_packets', { count: oscStatus.vrc.packetsReceived })}
              </span>
            )}
          </span>
          <span className="osc-item muted">
            {t('osc.send_target', { host: oscStatus.sendHost, port: oscStatus.sendPort })}
            <span className="osc-detail">
              {oscStatus.sendPortInUse
                ? t('osc.send_port_busy', { port: oscStatus.sendPort })
                : t('osc.send_port_free', { port: oscStatus.sendPort })}
            </span>
          </span>
        </section>
      )}

      {reloadError && <p className="reload-error">{reloadError}</p>}
      {moduleNotice && <p className="module-notice">{moduleNotice}</p>}
      {sdkNotice && <p className="module-notice">{sdkNotice}</p>}

      <div className="grid">
        {modules.map(m => (
          <article key={m.id} className={`card state-${m.state}`} onClick={() => openModule(m)}>
            <div className="card-top">
              <h2>{m.displayName}</h2>
              <div className="card-actions">
                {isModuleActive(m.state) && (
                  <button
                    type="button"
                    className="module-action deactivate-one"
                    title={t('modules.deactivate')}
                    disabled={actionsDisabled}
                    onClick={e => onDeactivateOne(e, m.id)}
                  >
                    ⏸
                  </button>
                )}
                {isModuleDisabled(m.state) && (
                  <button
                    type="button"
                    className="module-action activate-one"
                    title={t('modules.activate')}
                    disabled={actionsDisabled}
                    onClick={e => onActivateOne(e, m.id)}
                  >
                    ▶
                  </button>
                )}
                <button
                  type="button"
                  className="module-action reload-one"
                  title={t('modules.reload')}
                  disabled={actionsDisabled}
                  onClick={e => onReloadOne(e, m.id)}
                >
                  ↻
                </button>
              </div>
            </div>
            <div className="badges">
              {m.trust === 'ThirdParty' && <span className="badge warn">{t('module.trust.third_party')}</span>}
              {isModuleActive(m.state) ? (
                <span className="badge ok">{t('module.active')}</span>
              ) : (
                <span className="badge">{t('module.inactive')}</span>
              )}
              {m.version && <span className="badge muted">v{m.version}</span>}
            </div>
            {m.stateReasonKey && <p className="reason">{t(m.stateReasonKey)}</p>}
            {m.missingDependencies?.length > 0 && (
              <ul className="deps">
                {m.missingDependencies.map(d => (
                  <li key={d.moduleId}>{d.displayName}</li>
                ))}
              </ul>
            )}
            {m.trust === 'ThirdParty' && (
              <button
                className="approve"
                disabled={actionsDisabled}
                onClick={e => { e.stopPropagation(); approveModule(m.id).then(load); }}
              >
                {t('trust.approve')}
              </button>
            )}
          </article>
        ))}
      </div>

      {modal && (
        <div className="modal" onClick={() => setModal(null)}>
          <div className="modal-body" onClick={e => e.stopPropagation()}>
            <h3>{modal.displayName}</h3>
            <p>{modal.stateReasonKey ? t(modal.stateReasonKey) : t('module.inactive')}</p>
            {hintKey && <p className="hint">{t(hintKey)}</p>}
            {modal.debugDetail && (
              <div className="debug-detail">
                <p className="debug-detail-label">{t('module.debug_detail')}</p>
                <pre>{modal.debugDetail}</pre>
              </div>
            )}
            {modal.trust === 'ThirdParty' && (
              <button
                className="approve"
                disabled={actionsDisabled}
                onClick={() => approveModule(modal.id).then(() => { load(); setModal(null); })}
              >
                {t('trust.approve')}
              </button>
            )}
            <button
              type="button"
              className="reload-one"
              disabled={actionsDisabled}
              onClick={() => reloadModule(modal.id).then(() => { load(); setModal(null); })}
            >
              {t('modules.reload')}
            </button>
            {isModuleActive(modal.state) && (
              <button
                type="button"
                className="reload-one"
                disabled={actionsDisabled}
                onClick={() => deactivateModule(modal.id).then(() => { load(); setModal(null); }).catch(() => setReloadError(t('modules.deactivate_failed')))}
              >
                {t('modules.deactivate')}
              </button>
            )}
            {isModuleDisabled(modal.state) && (
              <button
                type="button"
                className="reload-one"
                disabled={actionsDisabled}
                onClick={() => activateModule(modal.id).then(() => { load(); setModal(null); }).catch(() => setReloadError(t('modules.activate_failed')))}
              >
                {t('modules.activate')}
              </button>
            )}
            <button className="modal-close" onClick={() => setModal(null)}>OK</button>
          </div>
        </div>
      )}

      {sdkInfo && (
        <footer className="page-footer">
          {t('sdk.footer', {
            host: sdkInfo.hostVersion,
            sdk: sdkInfo.sdkVersion || '—'
          })}
        </footer>
      )}
    </div>
  );
}
