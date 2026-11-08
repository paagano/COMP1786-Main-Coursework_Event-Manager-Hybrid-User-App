using System;
using System.Diagnostics;
using System.Threading;
using EventManagerHybridApp.Services;
using Microsoft.Maui.Networking;

namespace EventManagerHybridApp.Services;

// ---------------------------------------------------------
// APPLICATION OPERATING MODE
// ---------------------------------------------------------

public enum AppOperatingMode
{
    Online,
    Offline
}

// ---------------------------------------------------------
// OFFLINE MODE SERVICE
// ---------------------------------------------------------

public class OfflineModeService : IDisposable
{
    private readonly ConnectivityService _connectivityService;
    private readonly Timer _connectivityMonitor;

    private bool _hasInitializedMode;
    private bool _internetWasAvailable;
    private bool _disposed;

    // ---------------------------------------------------------
    // CURRENT OPERATING MODE
    // ---------------------------------------------------------

    public AppOperatingMode CurrentMode { get; private set; } =
        AppOperatingMode.Online;

    public bool IsOnlineMode =>
        CurrentMode == AppOperatingMode.Online;

    public bool IsOfflineMode =>
        CurrentMode == AppOperatingMode.Offline;

    public bool IsInternetAvailable =>
        _connectivityService.IsInternetAvailable;

    public bool IsInitialized =>
        _hasInitializedMode;

    // ---------------------------------------------------------
    // EVENTS
    // ---------------------------------------------------------

    public event EventHandler<AppOperatingMode>? ModeChanged;
    public event EventHandler? InternetRestored;
    public event EventHandler? InternetLost;
    public event EventHandler? InitialOfflineDetected;

    // ---------------------------------------------------------
    // CONSTRUCTOR
    // ---------------------------------------------------------

    public OfflineModeService(ConnectivityService connectivityService)
    {
        Debug.WriteLine("==================================================");
        Debug.WriteLine("OfflineModeService: CONSTRUCTOR STARTED");

        _connectivityService = connectivityService
            ?? throw new ArgumentNullException(nameof(connectivityService));

        _internetWasAvailable =
            _connectivityService.IsInternetAvailable;

        Debug.WriteLine(
            $"OfflineModeService: Initial internet availability = {_internetWasAvailable}");

        Debug.WriteLine(
            $"OfflineModeService: Initial network access = {_connectivityService.CurrentNetworkAccess}");

        _connectivityService.ConnectivityChanged += OnConnectivityChanged;

        Debug.WriteLine(
            "OfflineModeService: Subscribed to ConnectivityService.ConnectivityChanged");

        // Android may report a network transition before internet
        // validation completes. Polling catches the later transition
        // even when no second ConnectivityChanged event is raised.
        _connectivityMonitor = new Timer(
            CheckConnectivityTransitions,
            null,
            TimeSpan.FromSeconds(2),
            TimeSpan.FromSeconds(3));

        Debug.WriteLine(
            "OfflineModeService: Connectivity monitor started (2s initial, 3s interval)");

        Debug.WriteLine("OfflineModeService: CONSTRUCTOR COMPLETED");
        Debug.WriteLine("==================================================");
    }

    // ---------------------------------------------------------
    // INITIALIZE OPERATING MODE
    // ---------------------------------------------------------

    public void InitializeMode()
    {
        Debug.WriteLine("--------------------------------------------------");
        Debug.WriteLine("OfflineModeService: InitializeMode() called");

        if (_hasInitializedMode)
        {
            Debug.WriteLine(
                "OfflineModeService: Already initialized. Skipping.");
            return;
        }

        _hasInitializedMode = true;

        _internetWasAvailable =
            _connectivityService.IsInternetAvailable;

        Debug.WriteLine(
            $"OfflineModeService: Internet available during initialization = {_internetWasAvailable}");

        Debug.WriteLine(
            $"OfflineModeService: Network access = {_connectivityService.CurrentNetworkAccess}");

        if (_internetWasAvailable)
        {
            Debug.WriteLine(
                "OfflineModeService: Initial state is ONLINE");

            SetMode(AppOperatingMode.Online);
        }
        else
        {
            Debug.WriteLine(
                "OfflineModeService: Initial state is OFFLINE");

            SetMode(AppOperatingMode.Offline);

            Debug.WriteLine(
                $"OfflineModeService: InitialOfflineDetected subscribers = {InitialOfflineDetected?.GetInvocationList().Length ?? 0}");

            Debug.WriteLine(
                "OfflineModeService: RAISING InitialOfflineDetected EVENT");

            InitialOfflineDetected?.Invoke(this, EventArgs.Empty);

            Debug.WriteLine(
                "OfflineModeService: InitialOfflineDetected EVENT completed");
        }

        Debug.WriteLine(
            $"OfflineModeService: Initialization completed. Mode={CurrentMode}");
        Debug.WriteLine("--------------------------------------------------");
    }

    // ---------------------------------------------------------
    // SWITCH TO ONLINE MODE
    // ---------------------------------------------------------

    public bool SwitchToOnlineMode()
    {
        Debug.WriteLine("--------------------------------------------------");
        Debug.WriteLine("OfflineModeService: SwitchToOnlineMode() called");

        Debug.WriteLine(
            $"OfflineModeService: Internet available = {_connectivityService.IsInternetAvailable}");

        if (!_connectivityService.IsInternetAvailable)
        {
            Debug.WriteLine(
                "OfflineModeService: SwitchToOnlineMode FAILED - no internet");

            return false;
        }

        Debug.WriteLine(
            "OfflineModeService: Switching operating mode to ONLINE");

        SetMode(AppOperatingMode.Online);

        Debug.WriteLine(
            $"OfflineModeService: SwitchToOnlineMode completed. Mode={CurrentMode}");

        Debug.WriteLine("--------------------------------------------------");

        return true;
    }

    // ---------------------------------------------------------
    // SWITCH TO OFFLINE MODE
    // ---------------------------------------------------------

    public void SwitchToOfflineMode()
    {
        Debug.WriteLine("--------------------------------------------------");
        Debug.WriteLine("OfflineModeService: SwitchToOfflineMode() called");

        SetMode(AppOperatingMode.Offline);

        Debug.WriteLine(
            $"OfflineModeService: SwitchToOfflineMode completed. Mode={CurrentMode}");

        Debug.WriteLine("--------------------------------------------------");
    }

    // ---------------------------------------------------------
    // SET APPLICATION MODE
    // ---------------------------------------------------------

    private void SetMode(AppOperatingMode newMode)
    {
        Debug.WriteLine(
            $"OfflineModeService: SetMode requested. Current={CurrentMode}, Requested={newMode}");

        if (CurrentMode == newMode)
        {
            Debug.WriteLine(
                $"OfflineModeService: Mode unchanged ({CurrentMode}). ModeChanged will NOT be raised.");

            return;
        }

        CurrentMode = newMode;

        Debug.WriteLine(
            $"OfflineModeService: Operating mode changed to {CurrentMode}");

        Debug.WriteLine(
            $"OfflineModeService: ModeChanged subscribers = {ModeChanged?.GetInvocationList().Length ?? 0}");

        Debug.WriteLine(
            "OfflineModeService: RAISING ModeChanged EVENT");

        ModeChanged?.Invoke(this, newMode);

        Debug.WriteLine(
            "OfflineModeService: ModeChanged EVENT completed");
    }

    // ---------------------------------------------------------
    // CONNECTIVITY EVENT
    // ---------------------------------------------------------

    private void OnConnectivityChanged(
        object? sender,
        ConnectivityChangedEventArgs e)
    {
        Debug.WriteLine("==================================================");
        Debug.WriteLine("OfflineModeService: ConnectivityChanged EVENT RECEIVED");

        Debug.WriteLine(
            $"OfflineModeService: Event NetworkAccess = {e.NetworkAccess}");

        Debug.WriteLine(
            $"OfflineModeService: Event ConnectionProfiles = {string.Join(", ", e.ConnectionProfiles)}");

        Debug.WriteLine(
            $"OfflineModeService: Current validated NetworkAccess = {_connectivityService.CurrentNetworkAccess}");

        Debug.WriteLine(
            $"OfflineModeService: Current InternetAvailable = {_connectivityService.IsInternetAvailable}");

        Debug.WriteLine(
            $"OfflineModeService: Previous InternetAvailable = {_internetWasAvailable}");

        Debug.WriteLine(
            $"OfflineModeService: Current operating mode = {CurrentMode}");

        // Read the current validated state instead of relying solely
        // on the event argument, which can be an intermediate state.
        CheckConnectivityTransitions(null);

        Debug.WriteLine(
            "OfflineModeService: ConnectivityChanged processing completed");

        Debug.WriteLine("==================================================");
    }

    // ---------------------------------------------------------
    // CONNECTIVITY TRANSITION MONITOR
    // ---------------------------------------------------------

    private void CheckConnectivityTransitions(object? state)
    {
        if (_disposed)
        {
            Debug.WriteLine(
                "OfflineModeService: Connectivity check skipped - service disposed");

            return;
        }

        bool internetAvailable =
            _connectivityService.IsInternetAvailable;

        Debug.WriteLine(
            $"CONNECTIVITY CHECK | Internet={internetAvailable} | " +
            $"Previous={_internetWasAvailable} | " +
            $"Mode={CurrentMode} | Initialized={_hasInitializedMode}");

        Debug.WriteLine(
            $"CONNECTIVITY CHECK | NetworkAccess={_connectivityService.CurrentNetworkAccess}");

        // Avoid raising events before InitializeMode has established
        // the initial application state.
        if (!_hasInitializedMode)
        {
            Debug.WriteLine(
                "OfflineModeService: Not initialized. Updating previous internet state only.");

            _internetWasAvailable = internetAvailable;

            return;
        }

        // ---------------------------------------------------------
        // INTERNET RESTORED
        // ---------------------------------------------------------

        if (!_internetWasAvailable && internetAvailable)
        {
            Debug.WriteLine(
                "OfflineModeService: Internet transition detected OFFLINE -> INTERNET AVAILABLE");

            _internetWasAvailable = true;

            Debug.WriteLine(
                $"OfflineModeService: InternetRestored subscribers = {InternetRestored?.GetInvocationList().Length ?? 0}");

            Debug.WriteLine(
                "OfflineModeService: RAISING InternetRestored EVENT");

            InternetRestored?.Invoke(this, EventArgs.Empty);

            Debug.WriteLine(
                "OfflineModeService: InternetRestored EVENT completed");

            return;
        }

        // ---------------------------------------------------------
        // INTERNET LOST
        // ---------------------------------------------------------

        if (_internetWasAvailable && !internetAvailable)
        {
            Debug.WriteLine(
                "OfflineModeService: Internet transition detected INTERNET AVAILABLE -> OFFLINE");

            _internetWasAvailable = false;

            Debug.WriteLine(
                $"OfflineModeService: InternetLost subscribers = {InternetLost?.GetInvocationList().Length ?? 0}");

            Debug.WriteLine(
                "OfflineModeService: RAISING InternetLost EVENT");

            InternetLost?.Invoke(this, EventArgs.Empty);

            Debug.WriteLine(
                "OfflineModeService: InternetLost EVENT completed");
        }

        // ---------------------------------------------------------
        // NO TRANSITION
        // ---------------------------------------------------------

        Debug.WriteLine(
            $"OfflineModeService: No internet transition detected. Internet={internetAvailable}");
    }

    // ---------------------------------------------------------
    // CLEANUP
    // ---------------------------------------------------------

    public void Dispose()
    {
        if (_disposed)
        {
            Debug.WriteLine(
                "OfflineModeService: Dispose() called again. Skipping.");

            return;
        }

        Debug.WriteLine(
            "OfflineModeService: DISPOSING SERVICE");

        _disposed = true;

        _connectivityMonitor.Dispose();

        Debug.WriteLine(
            "OfflineModeService: Connectivity monitor disposed");

        _connectivityService.ConnectivityChanged -=
            OnConnectivityChanged;

        Debug.WriteLine(
            "OfflineModeService: ConnectivityChanged subscription removed");

        Debug.WriteLine(
            "OfflineModeService: DISPOSAL COMPLETED");
    }
}
