using System;
using System.Threading.Tasks;
using System.Linq;
using System.Threading;
using Microsoft.Maui.ApplicationModel;
using EventManagerHybridApp.Services;
using EventManagerHybridApp.Views;

namespace EventManagerHybridApp;

public partial class AppShell : Shell
{
    private readonly OfflineModeService _offlineModeService;
    private readonly EventRepository _eventRepository;
    private readonly SessionRepository _sessionRepository;

    private bool _isPromptDisplayed;
    private bool _isSynchronizing;
    private bool _isDisposed;

    // Independent connectivity monitor (does not change operating mode).
    private Timer? _internetMonitor;
    private bool _internetWasUnavailable;
    private int _restoredPromptQueued;

    // User-controlled banner state.
    private bool _isBannerExpanded;

    public AppShell(
        OfflineModeService offlineModeService,
        EventRepository eventRepository,
        SessionRepository sessionRepository)
    {
        InitializeComponent();

        _offlineModeService = offlineModeService
            ?? throw new ArgumentNullException(nameof(offlineModeService));

        _eventRepository = eventRepository
            ?? throw new ArgumentNullException(nameof(eventRepository));

        _sessionRepository = sessionRepository
            ?? throw new ArgumentNullException(nameof(sessionRepository));

        // ---------------------------------------------------------
        // SHELL ROUTES
        // ---------------------------------------------------------

        Routing.RegisterRoute(
            nameof(EventDetailsPage),
            typeof(EventDetailsPage));

        Routing.RegisterRoute(
            nameof(SessionsPage),
            typeof(SessionsPage));

        Routing.RegisterRoute(
            nameof(EventGalleryPage),
            typeof(EventGalleryPage));

        Routing.RegisterRoute(
            nameof(SessionGalleryPage),
            typeof(SessionGalleryPage));

        Routing.RegisterRoute(
            nameof(FullScreenPhotoPage),
            typeof(FullScreenPhotoPage));

        // ---------------------------------------------------------
        // OFFLINE MODE EVENTS
        // ---------------------------------------------------------

        _offlineModeService.InitialOfflineDetected +=
            OnInitialOfflineDetected;

        _offlineModeService.InternetRestored +=
            OnInternetRestored;

        _offlineModeService.InternetLost +=
            OnInternetLost;

        _offlineModeService.ModeChanged +=
            OnModeChanged;

        // ---------------------------------------------------------
        // INITIALIZE OPERATING MODE
        // ---------------------------------------------------------

        _offlineModeService.InitializeMode();

        // Internet available: minimized.
        // Internet unavailable: expanded.
        _isBannerExpanded =
            !_offlineModeService.IsInternetAvailable;

        UpdateOfflineBanner();
    }

    // ---------------------------------------------------------
    // INITIAL OFFLINE DETECTION
    // ---------------------------------------------------------

    private async void OnInitialOfflineDetected(
        object? sender,
        EventArgs e)
    {
        SetBannerExpanded(true);

        await MainThread.InvokeOnMainThreadAsync(
            ShowInitialOfflinePromptAsync);
    }

    private async Task ShowInitialOfflinePromptAsync()
    {
        if (_isPromptDisplayed || _isDisposed)
            return;

        _isPromptDisplayed = true;

        try
        {
            bool continueOffline = await DisplayAlert(
                "No Internet Connection",
                "The application cannot detect an internet connection.\n\n" +
                "Would you like to continue using cached events and sessions " +
                "in Offline Mode?",
                "Continue Offline",
                "Retry");

            if (continueOffline)
            {
                _offlineModeService.SwitchToOfflineMode();
            }
            else if (_offlineModeService.IsInternetAvailable)
            {
                if (_offlineModeService.SwitchToOnlineMode())
                {
                    await DisplayAlert(
                        "Online Mode",
                        "Internet connectivity is available. " +
                        "The application will use online services.",
                        "OK");
                }
            }
            else
            {
                await DisplayAlert(
                    "Still Offline",
                    "Internet connectivity is still unavailable. " +
                    "The application will remain in Offline Mode.",
                    "OK");

                _offlineModeService.SwitchToOfflineMode();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Initial offline prompt error: {ex}");
        }
        finally
        {
            _isPromptDisplayed = false;
            UpdateOfflineBanner();
        }
    }

    // ---------------------------------------------------------
    // INTERNET RESTORED
    // ---------------------------------------------------------

    private async void OnInternetRestored(
        object? sender,
        EventArgs e)
    {
        // Always expand when connectivity is restored.
        SetBannerExpanded(true);

        await MainThread.InvokeOnMainThreadAsync(
            ShowInternetRestoredPromptAsync);
    }

    private async Task ShowInternetRestoredPromptAsync()
    {
        if (_isPromptDisplayed || _isDisposed)
            return;

        if (_offlineModeService.IsOnlineMode)
        {
            UpdateOfflineBanner();
            return;
        }

        _isPromptDisplayed = true;

        try
        {
            bool switchOnline = await DisplayAlert(
                "Internet Restored",
                "Internet connectivity has been restored.\n\n" +
                "Would you like to switch to Online Mode and refresh " +
                "events and sessions from the cloud?",
                "Switch Online",
                "Stay Offline");

            if (switchOnline)
            {
                if (_offlineModeService.SwitchToOnlineMode())
                {
                    await SynchronizeCloudDataAsync();
                    SetBannerExpanded(false);
                }
                else
                {
                    await DisplayAlert(
                        "Connection Unavailable",
                        "Internet connectivity is no longer available.",
                        "OK");

                    _offlineModeService.SwitchToOfflineMode();
                    SetBannerExpanded(true);
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Internet restored prompt error: {ex}");
        }
        finally
        {
            _isPromptDisplayed = false;
            UpdateOfflineBanner();
        }
    }

    // ---------------------------------------------------------
    // INTERNET LOST
    // ---------------------------------------------------------

    private async void OnInternetLost(
        object? sender,
        EventArgs e)
    {
        // Automatically expand immediately when connectivity is lost.
        SetBannerExpanded(true);

        await MainThread.InvokeOnMainThreadAsync(
            ShowInternetLostPromptAsync);
    }

    private async Task ShowInternetLostPromptAsync()
    {
        if (_isDisposed)
            return;

        if (_offlineModeService.IsOfflineMode)
        {
            UpdateOfflineBanner();
            return;
        }

        if (_isPromptDisplayed)
        {
            UpdateOfflineBanner();
            return;
        }

        _isPromptDisplayed = true;

        try
        {
            bool switchOffline = await DisplayAlert(
                "Internet Connection Lost",
                "The internet connection is no longer available.\n\n" +
                "Would you like to switch to Offline Mode and use " +
                "locally cached events and sessions?",
                "Switch Offline",
                "Stay Online");

            if (switchOffline)
            {
                _offlineModeService.SwitchToOfflineMode();
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Internet lost prompt error: {ex}");
        }
        finally
        {
            _isPromptDisplayed = false;
            UpdateOfflineBanner();
        }
    }

    // ---------------------------------------------------------
    // OPERATING MODE CHANGED
    // ---------------------------------------------------------

    private void OnModeChanged(
        object? sender,
        AppOperatingMode mode)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            // Mode transitions should expose the status.
            SetBannerExpanded(
                mode == AppOperatingMode.Offline);

            UpdateOfflineBanner();
        });
    }

    // ---------------------------------------------------------
    // BANNER EXPAND / MINIMIZE
    // ---------------------------------------------------------

    private void OnBannerToggleClicked(
        object? sender,
        EventArgs e)
    {
        SetBannerExpanded(!_isBannerExpanded);
    }

    private void SetBannerExpanded(bool expanded)
    {
        _isBannerExpanded = expanded;
        UpdateOfflineBanner();
    }

    // ---------------------------------------------------------
    // UPDATE BANNER
    // ---------------------------------------------------------

    private void UpdateOfflineBanner()
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (_isDisposed)
                return;

            bool offline =
                _offlineModeService.IsOfflineMode;

            bool internet =
                _offlineModeService.IsInternetAvailable;

            OfflineBanner.IsVisible = true;

            OfflineBanner.BackgroundColor = offline
                ? Color.FromArgb("#B91C1C")
                : Color.FromArgb("#047857");

            OfflineBannerLabel.Text = offline
                ? (internet
                    ? "OFFLINE — Internet available"
                    : "OFFLINE — No internet")
                : (internet
                    ? "ONLINE — Internet connected"
                    : "ONLINE — Internet unavailable");

            SwitchModeButton.Text =
                offline ? "Switch to Online" : "Switch to Offline";

            SwitchModeButton.BackgroundColor = offline
                ? Color.FromArgb("#7F1D1D")
                : Color.FromArgb("#065F46");

            SwitchModeButton.IsEnabled =
                !offline || internet;

            SwitchModeButton.Opacity =
                SwitchModeButton.IsEnabled ? 1 : 0.55;

            // Expanded state.
            OfflineBannerLabel.IsVisible =
                _isBannerExpanded;

            SwitchModeButton.IsVisible =
                _isBannerExpanded;

            // Toggle arrow.
            BannerToggleButton.Text =
                _isBannerExpanded ? "‹" : "›";

            SemanticProperties.SetDescription(
                BannerToggleButton,
                _isBannerExpanded
                    ? "Minimize status banner"
                    : "Expand status banner");
        });
    }

    // ---------------------------------------------------------
    // CLOUD SYNCHRONIZATION
    // ---------------------------------------------------------

    private async Task SynchronizeCloudDataAsync()
    {
        if (_isSynchronizing)
            return;

        if (!_offlineModeService.IsInternetAvailable)
        {
            await DisplayAlert(
                "Synchronization",
                "Internet connectivity is no longer available.",
                "OK");

            return;
        }

        _isSynchronizing = true;

        bool eventsCompleted = false;
        bool dashboardRefreshCompleted = false;

        try
        {
            await DisplayAlert(
                "Synchronization",
                "Cloud synchronization will refresh events first, " +
                "then sessions for those events.",
                "Start");

            // -----------------------------------------------------
            // STEP 1: Synchronize events.
            // -----------------------------------------------------

            var cloudEvents =
                await _eventRepository.RefreshEventsFromCloudAsync();

            eventsCompleted = true;

            int eventCount = cloudEvents.Count(
                item => !item.Deleted);

            // -----------------------------------------------------
            // STEP 2: Synchronize sessions.
            // -----------------------------------------------------

            int sessionEventCount =
                await _sessionRepository.SynchronizeAllSessionsAsync(
                    cloudEvents);

            int activeEventCount = cloudEvents.Count(
                item => !item.Deleted);

            int failedSessionEventCount =
                Math.Max(
                    0,
                    activeEventCount - sessionEventCount);

            // -----------------------------------------------------
            // STEP 3: Refresh dashboard.
            // -----------------------------------------------------

            if (Shell.Current?.CurrentPage is MainPage mainPage)
            {
                await mainPage.RefreshAfterSynchronizationAsync();
                dashboardRefreshCompleted = true;
            }
            else
            {
                // Dashboard may not currently be visible.
                dashboardRefreshCompleted = true;
            }

            // -----------------------------------------------------
            // STEP 4: Accurate synchronization feedback.
            // -----------------------------------------------------

            string synchronizationStatus;
            string synchronizationMessage;

            if (failedSessionEventCount == 0)
            {
                synchronizationStatus =
                    "Synchronization Complete";

                synchronizationMessage =
                    "Cloud synchronization completed successfully.\n\n" +
                    $"Events synchronized: {eventCount}\n" +
                    $"Events with successful session synchronization: " +
                    $"{sessionEventCount}\n\n" +
                    "All event and session synchronization operations " +
                    "completed successfully.";
            }
            else
            {
                synchronizationStatus =
                    "Synchronization Partially Complete";

                synchronizationMessage =
                    "Event synchronization completed successfully, " +
                    "but some session synchronization operations failed.\n\n" +
                    $"Events synchronized: {eventCount}\n" +
                    $"Events with successful session synchronization: " +
                    $"{sessionEventCount}\n" +
                    $"Events with unsuccessful session synchronization: " +
                    $"{failedSessionEventCount}\n\n" +
                    "Previously cached sessions for unsuccessful events " +
                    "have been retained.";
            }

            if (!dashboardRefreshCompleted)
            {
                synchronizationMessage +=
                    "\n\nThe dashboard could not be refreshed.";
            }

            await DisplayAlert(
                synchronizationStatus,
                synchronizationMessage,
                "OK");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Cloud synchronization error: {ex}");

            // -----------------------------------------------------
            // STEP 5: Report actual failure stage.
            // -----------------------------------------------------

            string failureMessage;

            if (!eventsCompleted)
            {
                failureMessage =
                    "Event synchronization failed.\n\n" +
                    "Existing local event and session data " +
                    "has been retained.";
            }
            else
            {
                failureMessage =
                    "Events were synchronized successfully, " +
                    "but a subsequent synchronization operation failed.\n\n" +
                    "Existing cached session data has been retained " +
                    "where synchronization did not complete.";
            }

            failureMessage +=
                "\n\nDetails: " + ex.Message;

            await DisplayAlert(
                "Synchronization Failed",
                failureMessage,
                "OK");
        }
        finally
        {
            _isSynchronizing = false;
        }
    }

    // ---------------------------------------------------------
    // MANUAL MODE SWITCHING
    // ---------------------------------------------------------

    private async void OnSwitchModeClicked(
        object? sender,
        EventArgs e)
    {
        if (_isPromptDisplayed || _isDisposed)
            return;

        _isPromptDisplayed = true;

        try
        {
            if (_offlineModeService.IsOfflineMode)
            {
                // Switching from Offline to Online.
                if (!_offlineModeService.IsInternetAvailable)
                {
                    await DisplayAlert(
                        "No Internet Connection",
                        "Online Mode cannot be activated without internet access.",
                        "OK");

                    return;
                }

                bool confirmOnline = await DisplayAlert(
                    "Switch to Online Mode",
                    "The application will use online services.\n\n" +
                    "Events and sessions can then be refreshed from the cloud.",
                    "Switch Online",
                    "Cancel");

                if (confirmOnline)
                {
                    if (_offlineModeService.SwitchToOnlineMode())
                    {
                        await SynchronizeCloudDataAsync();
                        SetBannerExpanded(false);
                    }
                    else
                    {
                        await DisplayAlert(
                            "Connection Unavailable",
                            "Internet connectivity is no longer available.",
                            "OK");
                    }
                }
            }
            else
            {
                // Switching from Online to Offline.
                bool confirmOffline = await DisplayAlert(
                    "Switch to Offline Mode",
                    "The application will use locally cached events " +
                    "and sessions.\n\n" +
                    "Data changes will not be retrieved from the cloud.",
                    "Switch Offline",
                    "Cancel");

                if (confirmOffline)
                {
                    _offlineModeService.SwitchToOfflineMode();
                    SetBannerExpanded(true);
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Manual mode switching error: {ex}");
        }
        finally
        {
            _isPromptDisplayed = false;
            UpdateOfflineBanner();
        }
    }

    // ---------------------------------------------------------
    // CLEANUP
    // ---------------------------------------------------------

    protected override void OnDisappearing()
    {
        base.OnDisappearing();

        // AppShell remains alive during navigation.
        // Connectivity subscriptions are intentionally retained.
    }
}
