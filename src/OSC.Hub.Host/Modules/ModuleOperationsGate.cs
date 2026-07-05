namespace OSC.Hub.Host.Modules;

public sealed record ModuleInstallResult(
    bool Ok,
    string? Action,
    string? ModuleId,
    string? DisplayName,
    string? Version,
    string? Trust,
    string? Error);

public sealed record ModuleOperationSnapshot(
    bool Locked,
    string? OperationKind,
    string? Phase,
    string? ModuleId,
    string? DisplayName,
    int Progress,
    long BytesDownloaded,
    long BytesTotal,
    string? MessageKey,
    ModuleInstallResult? LastResult,
    SdkInstallResult? LastSdkResult);

public sealed class ModuleOperationsGate
{
    private readonly object _sync = new();
    private bool _locked;
    private string? _phase;
    private string? _moduleId;
    private string? _displayName;
    private int _progress;
    private long _bytesDownloaded;
    private long _bytesTotal;
    private string? _operationKind;
    private ModuleInstallResult? _lastResult;
    private SdkInstallResult? _lastSdkResult;

    public event Action<ModuleOperationSnapshot>? Changed;

    public bool IsLocked
    {
        get { lock (_sync) return _locked; }
    }

    public ModuleOperationSnapshot Snapshot()
    {
        lock (_sync)
        {
            return new ModuleOperationSnapshot(
                _locked,
                _operationKind,
                _phase,
                _moduleId,
                _displayName,
                _progress,
                _bytesDownloaded,
                _bytesTotal,
                _phase is null ? null : $"{(_operationKind == "sdk" ? "sdk.install.phase" : "install.phase")}.{_phase}",
                _lastResult,
                _lastSdkResult);
        }
    }

    public IDisposable Acquire(string moduleId, string? displayName = null, string operationKind = "module")
    {
        lock (_sync)
        {
            if (_locked)
                throw new InvalidOperationException("module_operation_in_progress");

            _locked = true;
            _operationKind = operationKind;
            _moduleId = moduleId;
            _displayName = displayName;
            _phase = "downloading";
            _progress = 0;
            _bytesDownloaded = 0;
            _bytesTotal = 0;
        }

        Notify();
        return new ReleaseHandle(this);
    }

    public void SetPhase(string phase, int progress, long? bytesDownloaded = null, long? bytesTotal = null)
    {
        lock (_sync)
        {
            if (!_locked)
                return;

            _phase = phase;
            _progress = Math.Clamp(progress, 0, 100);
            if (bytesDownloaded.HasValue)
                _bytesDownloaded = bytesDownloaded.Value;
            if (bytesTotal.HasValue)
                _bytesTotal = bytesTotal.Value;
        }

        Notify();
    }

    public void SetDisplayName(string displayName)
    {
        lock (_sync)
        {
            if (!_locked)
                return;
            _displayName = displayName;
        }

        Notify();
    }

    public void SetModuleId(string moduleId)
    {
        lock (_sync)
        {
            if (!_locked)
                return;
            _moduleId = moduleId;
        }

        Notify();
    }

    public void SetResult(ModuleInstallResult? result)
    {
        lock (_sync)
        {
            _lastResult = result;
        }

        Notify();
    }

    public void SetSdkResult(SdkInstallResult? result)
    {
        lock (_sync)
        {
            _lastSdkResult = result;
        }

        Notify();
    }

    private void Release()
    {
        lock (_sync)
        {
            _locked = false;
            _operationKind = null;
            _phase = null;
            _moduleId = null;
            _displayName = null;
            _progress = 0;
            _bytesDownloaded = 0;
            _bytesTotal = 0;
            _lastResult = null;
            _lastSdkResult = null;
        }

        Notify();
    }

    private void Notify() => Changed?.Invoke(Snapshot());

    private sealed class ReleaseHandle(ModuleOperationsGate gate) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            gate.Release();
        }
    }
}
