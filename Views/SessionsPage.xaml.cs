
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;
using Microsoft.Maui.ApplicationModel;
using EventManagerHybridApp.Services;

namespace EventManagerHybridApp.Views;

public partial class SessionsPage : ContentPage, IQueryAttributable
{
    private long _eventId;
    private string _eventName = "Event Sessions";

    private bool _isLoading;
    private bool _hasReceivedNavigationData;
    private bool _hasLoadedSessions;
    private bool _isPageActive;
    private bool _reloadRequested;

    private readonly SessionRepository _sessionRepository;
    private readonly OfflineModeService _offlineModeService;

    // ---------------------------------------------------------
    // CONSTRUCTOR - DEPENDENCY INJECTION
    // ---------------------------------------------------------

    public SessionsPage(
        SessionRepository sessionRepository,
        OfflineModeService offlineModeService)
    {
        InitializeComponent();

        _sessionRepository = sessionRepository
            ?? throw new ArgumentNullException(nameof(sessionRepository));

        _offlineModeService = offlineModeService
            ?? throw new ArgumentNullException(nameof(offlineModeService));
    }

    // ---------------------------------------------------------
    // RECEIVE EVENT DATA FROM SHELL NAVIGATION
    // ---------------------------------------------------------

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("EventId", out object? eventIdValue)
            && eventIdValue != null
            && long.TryParse(eventIdValue.ToString(), out long eventId))
        {
            _eventId = eventId;
            _hasReceivedNavigationData = true;
            _hasLoadedSessions = false;
        }

        if (query.TryGetValue("EventName", out object? eventNameValue)
            && eventNameValue != null)
        {
            _eventName = eventNameValue.ToString()
                ?? "Event Sessions";
        }

        EventNameLabel.Text = _eventName;
    }

    // ---------------------------------------------------------
    // PAGE APPEARING
    // ---------------------------------------------------------

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        _isPageActive = true;

        _offlineModeService.ModeChanged -= OnOperatingModeChanged;
        _offlineModeService.ModeChanged += OnOperatingModeChanged;

        if (!_hasReceivedNavigationData)
        {
            StatusLabel.Text = "Event information was not received.";
            return;
        }

        if (!_hasLoadedSessions)
        {
            await LoadSessionsAsync();
        }
    }

    // ---------------------------------------------------------
    // PAGE DISAPPEARING
    // ---------------------------------------------------------

    protected override void OnDisappearing()
    {
        _isPageActive = false;

        _offlineModeService.ModeChanged -= OnOperatingModeChanged;

        base.OnDisappearing();
    }

    // ---------------------------------------------------------
    // OPERATING MODE CHANGE
    // ---------------------------------------------------------


    private void OnOperatingModeChanged(
        object? sender,
        AppOperatingMode mode)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (!_isPageActive || !_hasReceivedNavigationData)
                return;

            _hasLoadedSessions = false;

            if (_isLoading)
            {
                _reloadRequested = true;
                return;
            }

            await LoadSessionsAsync();
        });
    }


    // ---------------------------------------------------------
    // LOAD SESSIONS THROUGH SESSION REPOSITORY
    // ---------------------------------------------------------

    private async Task LoadSessionsAsync()
    {
        if (_isLoading)
        {
            _reloadRequested = true;
            return;
        }

        _isLoading = true;

        try
        {
            LoadingIndicator.IsVisible = true;
            LoadingIndicator.IsRunning = true;

            StatusLabel.Text = _offlineModeService.IsOfflineMode
                ? "Loading cached sessions..."
                : "Loading sessions...";

            SessionCountLabel.Text = "Sessions";

            SessionsCollectionView.ItemsSource = null;

            // -----------------------------------------------------
            // RETRIEVE SESSIONS
            // -----------------------------------------------------
            // ONLINE:
            // Refresh sessions from Firestore.
            //
            // OFFLINE:
            // Read sessions from SQLite without cloud requests.
            // -----------------------------------------------------

            var sessions = await _sessionRepository
                .GetSessionsForEventAsync(
                    _eventId,
                    refreshFromCloud: !_offlineModeService.IsOfflineMode);

            // -----------------------------------------------------
            // ORDER SESSIONS BY TIME
            // -----------------------------------------------------

            var orderedSessions = sessions
                .OrderBy(session => session.Time)
                .ToList();

            // -----------------------------------------------------
            // MAP LOCAL SESSION ENTITIES TO DISPLAY MODEL
            // -----------------------------------------------------

            var displaySessions = orderedSessions
                .Where(session => !session.Deleted)
                .Select(session => new SessionDisplayModel
                {
                    LocalId = session.LocalId,

                    Name = string.IsNullOrWhiteSpace(session.Name)
                        ? "Untitled Session"
                        : session.Name,

                    Time = string.IsNullOrWhiteSpace(session.Time)
                        ? "Time not specified"
                        : session.Time,

                    Speaker = string.IsNullOrWhiteSpace(session.Speaker)
                        ? "Speaker not specified"
                        : session.Speaker,

                    Room = string.IsNullOrWhiteSpace(session.Room)
                        ? "Room not specified"
                        : session.Room,

                    Type = string.IsNullOrWhiteSpace(session.Type)
                        ? "Session"
                        : session.Type,

                    Description = string.IsNullOrWhiteSpace(session.Description)
                        ? "No description available."
                        : session.Description
                })
                .ToList();

            // -----------------------------------------------------
            // DISPLAY SESSIONS
            // -----------------------------------------------------

            SessionsCollectionView.ItemsSource = displaySessions;

            int count = displaySessions.Count;

            SessionCountLabel.Text =
                count == 1 ? "1 Session" : $"{count} Sessions";

            if (count == 0)
            {
                StatusLabel.Text = _offlineModeService.IsOfflineMode
                    ? "No cached sessions are available for this event."
                    : "No sessions have been published for this event.";
            }
            else
            {
                StatusLabel.Text = _offlineModeService.IsOfflineMode
                    ? $"Showing {count} cached session(s)."
                    : $"Showing {count} session(s).";
            }

            _hasLoadedSessions = true;
        }
        catch (Exception ex)
        {
            StatusLabel.Text = "Unable to load sessions.";

            await DisplayAlert(
                "Sessions Error",
                $"An error occurred while retrieving sessions:\n\n{ex.Message}",
                "OK");
        }
        finally
        {
            LoadingIndicator.IsRunning = false;
            LoadingIndicator.IsVisible = false;

            _isLoading = false;

            // -----------------------------------------------------
            // PROCESS PENDING RELOAD
            // -----------------------------------------------------

            if (_reloadRequested && _isPageActive)
            {
                _reloadRequested = false;
                _hasLoadedSessions = false;

                await LoadSessionsAsync();
            }
        }
    }

    // ---------------------------------------------------------
    // VIEW SESSION PHOTOS
    // ---------------------------------------------------------

    private async void OnViewSessionPhotosClicked(
        object sender,
        EventArgs e)
    {
        if (sender is not Button button
            || button.BindingContext is not SessionDisplayModel session)
        {
            return;
        }

        if (session.LocalId <= 0)
        {
            await DisplayAlert(
                "Session Photos",
                "The session ID is invalid. Unable to open its photo gallery.",
                "OK");

            return;
        }

        // Preserve existing session gallery navigation.

        await Shell.Current.GoToAsync(
            nameof(SessionGalleryPage),
            true,
            new Dictionary<string, object>
            {
                ["SessionId"] = session.LocalId,
                ["SessionName"] = session.Name,
                ["EventId"] = _eventId,
                ["EventName"] = _eventName
            });
    }

    // ---------------------------------------------------------
    // REFRESH
    // ---------------------------------------------------------

    private async void OnRefreshClicked(object sender, EventArgs e)
    {
        if (!_hasReceivedNavigationData)
            return;

        _hasLoadedSessions = false;

        await LoadSessionsAsync();
    }

    // ---------------------------------------------------------
    // BACK NAVIGATION
    // ---------------------------------------------------------

    private async void OnBackClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync("..");
    }

    // ---------------------------------------------------------
    // SESSION DISPLAY MODEL
    // ---------------------------------------------------------

    private class SessionDisplayModel
    {
        public long LocalId { get; set; }

        public string Name { get; set; } = string.Empty;

        public string Time { get; set; } = string.Empty;

        public string Speaker { get; set; } = string.Empty;

        public string Room { get; set; } = string.Empty;

        public string Type { get; set; } = string.Empty;

        public string Description { get; set; } = string.Empty;
    }
}
