using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using EventManagerHybridApp.Services;
using EventManagerHybridApp.Models;
using EventManagerHybridApp.Models.Local;
using EventManagerHybridApp.Views;

using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Extensions.DependencyInjection;

namespace EventManagerHybridApp;

public partial class MainPage : ContentPage
{
    private EventRepository? _eventRepository;
    private SessionRepository? _sessionRepository;
    private OfflineModeService? _offlineModeService;

    // Prevent multiple synchronization prompts from being displayed.
    private bool _isSyncPromptOpen;

    private List<Dictionary<string, object>> _allEvents = new();

    private bool _eventsLoaded;
    private bool _isLoading;
    private bool _isNavigatingToEventDetails;
    private bool _isDisposed;
    private bool _showFavoritesOnly;
    private bool _dashboardHeaderExpanded = true;
    private Color? _refreshButtonOriginalColor;
    private bool _isRefreshButtonBusy;
    private readonly List<(View Content, Button Toggle)> _eventCardToggles = new();

    public MainPage()
    {
        InitializeComponent();
    }

    // ---------------------------------------------------------
    // PAGE INITIALIZATION
    // ---------------------------------------------------------

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        _isDisposed = false;

        // -----------------------------------------------------
        // RESOLVE SERVICES THROUGH DEPENDENCY INJECTION
        // -----------------------------------------------------

        if (_eventRepository == null ||
            _sessionRepository == null ||
            _offlineModeService == null)
        {
            var services = Application.Current?
                .Handler?
                .MauiContext?
                .Services;

            _eventRepository =
                services?.GetService<EventRepository>();

            _sessionRepository =
                services?.GetService<SessionRepository>();

            _offlineModeService =
                services?.GetService<OfflineModeService>();
        }

        // -----------------------------------------------------
        // SUBSCRIBE TO OPERATING MODE CHANGES
        // -----------------------------------------------------

        if (_offlineModeService != null)
        {
            _offlineModeService.ModeChanged -=
                OnOperatingModeChanged;

            _offlineModeService.ModeChanged +=
                OnOperatingModeChanged;

        }

        // -----------------------------------------------------
        // LOAD EVENTS
        // -----------------------------------------------------

        if (!_eventsLoaded)
        {
            await LoadEventsAsync();
        }
    }

    // ---------------------------------------------------------
    // PAGE DISAPPEARING
    // ---------------------------------------------------------

    protected override void OnDisappearing()
    {
        base.OnDisappearing();

        // Keep service instances, but unsubscribe from mode events
        // while the page is not visible.
        if (_offlineModeService != null)
        {
            _offlineModeService.ModeChanged -=
                OnOperatingModeChanged;

        }
    }

    // ---------------------------------------------------------
    // SHELL-INITIATED CLOUD SYNCHRONIZATION
    // AppShell owns connectivity prompts and invokes this method
    // after the user confirms synchronization.
    // ---------------------------------------------------------

    public async Task SynchronizeFromShellAsync()
    {
        if (_isDisposed || _isSyncPromptOpen)
            return;

        _isSyncPromptOpen = true;

        try
        {
            await SynchronizeCloudDataAsync();
        }
        finally
        {
            _isSyncPromptOpen = false;
        }
    }

    private async Task SynchronizeCloudDataAsync()
    {
        if (_eventRepository == null || _sessionRepository == null)
        {
            await DisplayAlert(
                "Synchronization",
                "Synchronization services could not be resolved.",
                "OK");
            return;
        }

        if (_offlineModeService?.IsInternetAvailable != true)
        {
            await DisplayAlert(
                "Synchronization",
                "Internet connectivity is no longer available.",
                "OK");
            return;
        }

        bool eventsSynchronized = false;
        int synchronizedEventCount = 0;
        int synchronizedSessionEventCount = 0;

        try
        {
            // Refresh the event snapshot from Firestore.
            List<LocalEvent> synchronizedEvents =
                await _eventRepository.RefreshEventsFromCloudAsync();

            eventsSynchronized = true;

            synchronizedEventCount =
                synchronizedEvents.Count(eventItem => !eventItem.Deleted);

            // Refresh sessions for each non-deleted event.
            synchronizedSessionEventCount =
                await _sessionRepository.SynchronizeAllSessionsAsync(
                    synchronizedEvents);

            // Reload the dashboard from SQLite. This keeps the current
            // Online/Offline operating mode unchanged.
            _eventsLoaded = false;
            await LoadEventsAsync();

            await DisplayAlert(
                "Synchronization Complete",
                $"Events synchronized: {synchronizedEventCount}\\n" +
                $"Events with successful session synchronization: " +
                $"{synchronizedSessionEventCount}\\n\\n" +
                "Your locally cached data has been updated.",
                "OK");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"Cloud synchronization error: {ex}");

            await DisplayAlert(
                "Synchronization",
                eventsSynchronized
                    ? "Events were synchronized, but the synchronization " +
                      "process encountered an error.\\n\\n" + ex.Message
                    : "Event synchronization failed. Your existing local " +
                      "data has been retained.\\n\\n" + ex.Message,
                "OK");
        }
    }

    // ---------------------------------------------------------
    // OPERATING MODE CHANGED
    // ---------------------------------------------------------

    private void OnOperatingModeChanged(
        object? sender,
        AppOperatingMode mode)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (_isDisposed)
                return;

            // Prevent stale cached/cloud data from being treated
            // as the latest data after a mode switch.
            _eventsLoaded = false;

            await LoadEventsAsync();
        });
    }

    // ---------------------------------------------------------
    // REFRESH AFTER APP SHELL SYNCHRONIZATION
    // ---------------------------------------------------------

    public async Task RefreshAfterSynchronizationAsync()
    {
        if (_isDisposed)
            return;

        _eventsLoaded = false;
        await LoadEventsAsync();
    }

    // ---------------------------------------------------------
    // LOAD EVENTS THROUGH EVENT REPOSITORY
    // ---------------------------------------------------------

    private async Task LoadEventsAsync()
    {
        if (_isLoading)
            return;

        _isLoading = true;

        try
        {
            // -----------------------------------------------------
            // CHECK REPOSITORY
            // -----------------------------------------------------

            if (_eventRepository == null)
            {
                await DisplayAlert(
                    "Events Connection Error",
                    "EventRepository could not be resolved.",
                    "OK");

                return;
            }

            // -----------------------------------------------------
            // INITIALISE SQLITE DATABASE
            // -----------------------------------------------------

            await AppDatabase.Instance.InitializeAsync();

            // -----------------------------------------------------
            // DETERMINE OPERATING MODE
            // -----------------------------------------------------

            bool offlineMode =
                _offlineModeService?.IsOfflineMode ?? false;

            List<LocalEvent> localEvents;

            // -----------------------------------------------------
            // OFFLINE MODE
            // -----------------------------------------------------
            // Retrieve events exclusively from SQLite.
            // No Firestore refresh is requested.
            // -----------------------------------------------------

            if (offlineMode)
            {
                localEvents =
                    await _eventRepository.GetEventsAsync(
                        refreshFromCloud: false);
            }
            else
            {
                // -------------------------------------------------
                // ONLINE MODE
                // -------------------------------------------------
                // Attempt cloud refresh.
                // EventRepository falls back to SQLite if cloud
                // retrieval fails.
                // -------------------------------------------------

                localEvents =
                    await _eventRepository.GetEventsAsync(
                        refreshFromCloud: true);
            }

            // -----------------------------------------------------
            // CONVERT LOCAL EVENT ENTITIES INTO DICTIONARIES
            // -----------------------------------------------------
            // Preserve compatibility with EventDetailsPage and
            // the existing event-card implementation.
            // -----------------------------------------------------

            _allEvents = localEvents
                .Where(eventItem => !eventItem.Deleted)
                .Select(ConvertLocalEventToDictionary)
                .ToList();

            _eventsLoaded = true;

            // -----------------------------------------------------
            // UPDATE DASHBOARD AND EVENT CARDS
            // -----------------------------------------------------

            UpdateDashboardCounts();

            DisplayEvents(_allEvents);

            // -----------------------------------------------------
            // UPDATE MODE INDICATOR
            // -----------------------------------------------------

            UpdateOperatingModeIndicator();
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"LoadEventsAsync error: {ex}");

            await DisplayAlert(
                "Events",
                $"Unable to load events.\n{ex.Message}",
                "OK");
        }
        finally
        {
            _isLoading = false;
        }
    }

    // ---------------------------------------------------------
    // CONVERT LOCAL EVENT TO EXISTING EVENT DICTIONARY
    // ---------------------------------------------------------

    private static Dictionary<string, object>
        ConvertLocalEventToDictionary(LocalEvent eventItem)
    {
        return new Dictionary<string, object>
        {
            ["localId"] = eventItem.LocalId,
            ["firestoreDocumentId"] =
                eventItem.FirestoreDocumentId,

            ["name"] = eventItem.Name,
            ["date"] = eventItem.Date,
            ["location"] = eventItem.Location,
            ["organiser"] = eventItem.Organiser,
            ["description"] = eventItem.Description,
            ["contactEmail"] = eventItem.ContactEmail,
            ["contactPhone"] = eventItem.ContactPhone,
            ["status"] = eventItem.Status,
            ["type"] = eventItem.Type,
            ["recordType"] = eventItem.RecordType,
            ["deleted"] = eventItem.Deleted,
            ["isFavorite"] = eventItem.IsFavorite
        };
    }

    // ---------------------------------------------------------
    // OPERATING MODE INDICATOR
    // ---------------------------------------------------------

    private void UpdateOperatingModeIndicator()
    {
        // AppShell owns the persistent offline banner.
        // This method intentionally does not modify the
        // event-card layout or duplicate the banner.
    }

    // ---------------------------------------------------------
    // DASHBOARD COUNTS
    // ---------------------------------------------------------

    private void UpdateDashboardCounts()
    {
        TotalEventsLabel.Text =
            _allEvents.Count.ToString();

        var displayedEvents = GetDisplayedEvents();

        EventsCountLabel.Text =
            $"{displayedEvents.Count} event" +
            $"{(displayedEvents.Count == 1 ? "" : "s")}";

        UpcomingEventsLabel.Text = _allEvents.Count.ToString();
        MyEventsLabel.Text = "0";
        FavoritesCountLabel.Text =
            _allEvents.Count(eventData => GetFavorite(eventData)).ToString();
    }

    // ---------------------------------------------------------
    // COLLAPSIBLE DASHBOARD HEADER
    // ---------------------------------------------------------

    private void OnDashboardHeaderToggleClicked(object? sender, EventArgs e)
    {
        _dashboardHeaderExpanded = !_dashboardHeaderExpanded;
        DashboardExpandedContent.IsVisible = _dashboardHeaderExpanded;
        DashboardHeaderToggle.Text = _dashboardHeaderExpanded ? "⌃" : "⌄";
    }

    // ---------------------------------------------------------
    // EXPAND / COLLAPSE ALL EVENT CARDS
    // ---------------------------------------------------------

    private void OnExpandCollapseAllClicked(object? sender, EventArgs e)
    {
        bool expand = _eventCardToggles.Any(item => !item.Content.IsVisible);
        foreach (var item in _eventCardToggles)
        {
            item.Content.IsVisible = expand;
            item.Toggle.Text = expand ? "⌃" : "⌄";
        }

        UpdateExpandCollapseAllButton();
    }

    private void UpdateExpandCollapseAllButton()
    {
        bool allExpanded = _eventCardToggles.Count > 0 &&
                           _eventCardToggles.All(item => item.Content.IsVisible);
        ExpandCollapseAllButton.Text = allExpanded ? "Collapse All" : "Expand All";
        ExpandCollapseAllButton.IsEnabled = _eventCardToggles.Count > 0;
    }

    // ---------------------------------------------------------
    // DISPLAY EVENT CARDS
    // ---------------------------------------------------------

    private void DisplayEvents(
        List<Dictionary<string, object>> events)
    {
        EventsContainer.Children.Clear();
        _eventCardToggles.Clear();
        UpdateExpandCollapseAllButton();

        if (events == null || events.Count == 0)
        {
            var emptyCard = new Border
            {
                Padding = 18,
                BackgroundColor = Colors.White,
                Stroke = Color.FromArgb("#E2E8F0"),
                StrokeThickness = 1,
                StrokeShape = new RoundRectangle
                {
                    CornerRadius = 16
                }
            };

            emptyCard.Content = new VerticalStackLayout
            {
                Spacing = 10,
                Children =
                {
                    new Label
                    {
                        Text = "📅",
                        FontSize = 42,
                        HorizontalOptions =
                            LayoutOptions.Center
                    },

                    new Label
                    {
                        Text = "No events available",
                        FontSize = 16,
                        FontAttributes =
                            FontAttributes.Bold,
                        TextColor =
                            Color.FromArgb("#1E293B"),
                        HorizontalOptions =
                            LayoutOptions.Center
                    },

                    new Label
                    {
                        Text =
                            "Published events will appear here.",
                        FontSize = 13,
                        TextColor =
                            Color.FromArgb("#64748B"),
                        HorizontalOptions =
                            LayoutOptions.Center
                    }
                }
            };

            EventsContainer.Children.Add(emptyCard);
            return;
        }

        foreach (var eventData in events)
        {
            EventsContainer.Children.Add(
                CreateEventCard(eventData));
        }
    }

    // ---------------------------------------------------------
    // CREATE EVENT CARD
    // ---------------------------------------------------------

    private Border CreateEventCard(
        Dictionary<string, object> eventData)
    {
        string name = GetValue(
            eventData,
            new[] { "name", "eventName", "title" },
            "Untitled Event");

        string date = GetFormattedDate(
            GetValue(
                eventData,
                new[] { "date", "eventDate", "startDate" },
                "Date not specified"));

        string location = GetValue(
            eventData,
            new[] { "location", "venue", "eventLocation" },
            "Location not specified");

        string organiser = GetValue(
            eventData,
            new[]
            {
                "organiser",
                "organizer",
                "organiserName",
                "createdBy"
            },
            "Organiser not specified");

        string description = GetValue(
            eventData,
            new[]
            {
                "description",
                "details",
                "eventDescription"
            },
            "No description available.");

        string status = GetValue(
            eventData,
            new[] { "status", "eventStatus" },
            "Published");

        // -----------------------------------------------------
        // EVENT CARD
        // -----------------------------------------------------

        var card = new Border
        {
            Padding = 14,
            BackgroundColor = Colors.White,
            Stroke = Color.FromArgb("#E2E8F0"),
            StrokeThickness = 1,
            StrokeShape = new RoundRectangle
            {
                CornerRadius = 16
            }
        };

        var layout = new VerticalStackLayout
        {
            Spacing = 12
        };

        // Card summary row is always visible; details expand below it.
        var cardHeader = new Grid
        {
            ColumnDefinitions = new ColumnDefinitionCollection
            {
                new ColumnDefinition { Width = GridLength.Star },
                new ColumnDefinition { Width = GridLength.Auto }
            },
            ColumnSpacing = 8
        };
        var summaryLabel = new Label
        {
            Text = name,
            FontSize = 17,
            FontAttributes = FontAttributes.Bold,
            TextColor = Color.FromArgb("#1E293B"),
            VerticalOptions = LayoutOptions.Center
        };
        var cardToggle = new Button
        {
            Text = "⌄",
            FontSize = 17,
            WidthRequest = 38,
            HeightRequest = 36,
            Padding = 0,
            CornerRadius = 10,
            BackgroundColor = Color.FromArgb("#DBEAFE"),
            TextColor = Color.FromArgb("#2563EB")
        };
        cardHeader.Add(summaryLabel, 0, 0);
        cardHeader.Add(cardToggle, 1, 0);
        layout.Children.Add(cardHeader);

        var detailsLayout = new VerticalStackLayout { Spacing = 12, IsVisible = false };
        cardToggle.Clicked += (sender, e) =>
        {
            detailsLayout.IsVisible = !detailsLayout.IsVisible;
            cardToggle.Text = detailsLayout.IsVisible ? "⌃" : "⌄";
            UpdateExpandCollapseAllButton();
        };
        _eventCardToggles.Add((detailsLayout, cardToggle));

        // -----------------------------------------------------
        // EVENT BANNER
        // -----------------------------------------------------

        var banner = new Border
        {
            BackgroundColor =
                Color.FromArgb("#DBEAFE"),
            HeightRequest = 110,
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle
            {
                CornerRadius = 12
            }
        };

        banner.Content = new Label
        {
            Text = "📅",
            FontSize = 42,
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.Center
        };

        detailsLayout.Children.Add(banner);

        // -----------------------------------------------------
        // EVENT NAME
        // -----------------------------------------------------

        detailsLayout.Children.Add(new Label
        {
            Text = name,
            FontSize = 18,
            FontAttributes = FontAttributes.Bold,
            TextColor = Color.FromArgb("#1E293B")
        });

        // -----------------------------------------------------
        // DESCRIPTION
        // -----------------------------------------------------

        detailsLayout.Children.Add(new Label
        {
            Text = description,
            FontSize = 13,
            TextColor = Color.FromArgb("#64748B"),
            MaxLines = 3
        });

        // -----------------------------------------------------
        // EVENT INFORMATION
        // -----------------------------------------------------

        detailsLayout.Children.Add(
            CreateInfoLabel($"📅  {date}"));

        detailsLayout.Children.Add(
            CreateInfoLabel($"📍  {location}"));

        detailsLayout.Children.Add(
            CreateInfoLabel($"👤  {organiser}"));

        // -----------------------------------------------------
        // EVENT STATUS
        // -----------------------------------------------------

        detailsLayout.Children.Add(new Label
        {
            Text = $"Status: {status}",
            FontSize = 12,
            FontAttributes = FontAttributes.Bold,
            TextColor = Color.FromArgb("#0F766E")
        });

        // -----------------------------------------------------
        // FAVOURITE TOGGLE
        // -----------------------------------------------------

        bool isFavorite = GetFavorite(eventData);

        var favoriteButton = new Button
        {
            Text = isFavorite ? "♥  Remove Favourite" : "♡  Add to Favourites",
            FontSize = 13,
            FontAttributes = FontAttributes.Bold,
            TextColor = isFavorite ? Color.FromArgb("#BE123C") : Color.FromArgb("#475569"),
            BackgroundColor = isFavorite ? Color.FromArgb("#FFF1F2") : Color.FromArgb("#F1F5F9"),
            CornerRadius = 10,
            HeightRequest = 42
        };

        favoriteButton.Clicked += async (sender, e) =>
        {
            await ToggleFavoriteAsync(eventData, favoriteButton);
        };

        detailsLayout.Children.Add(favoriteButton);

        // -----------------------------------------------------
        // VIEW DETAILS BUTTON
        // -----------------------------------------------------

        var viewDetailsButton = new Button
        {
            Text = "View Details  →",
            FontSize = 14,
            FontAttributes = FontAttributes.Bold,
            TextColor = Colors.White,
            BackgroundColor =
                Color.FromArgb("#2563EB"),
            CornerRadius = 10,
            HeightRequest = 46,
            HorizontalOptions =
                LayoutOptions.Fill,
            Padding = new Thickness(16, 10),
            Margin = new Thickness(0, 4, 0, 0)
        };

        viewDetailsButton.Clicked += async (sender, e) =>
        {
            await OpenEventDetailsAsync(eventData);
        };

        detailsLayout.Children.Add(viewDetailsButton);

        layout.Children.Add(detailsLayout);
        card.Content = layout;
        UpdateExpandCollapseAllButton();

        // -----------------------------------------------------
        // Navigation is intentionally performed by the explicit View Details button.
        return card;
    }

    // ---------------------------------------------------------
    // OPEN EVENT DETAILS
    // ---------------------------------------------------------

    private async Task OpenEventDetailsAsync(
        Dictionary<string, object> eventData)
    {
        if (eventData == null ||
            _isNavigatingToEventDetails)
            return;

        _isNavigatingToEventDetails = true;

        try
        {
            if (Shell.Current == null)
            {
                await DisplayAlert(
                    "Navigation Error",
                    "Shell navigation is unavailable.",
                    "OK");

                return;
            }

            await Shell.Current.GoToAsync(
                nameof(EventDetailsPage),
                true,
                new Dictionary<string, object>
                {
                    ["EventData"] = eventData
                });
        }
        catch (Exception ex)
        {
            await DisplayAlert(
                "Event Details Navigation Error",
                ex.ToString(),
                "OK");
        }
        finally
        {
            _isNavigatingToEventDetails = false;
        }
    }

    // ---------------------------------------------------------
    // INFORMATION LABEL
    // ---------------------------------------------------------

    private Label CreateInfoLabel(string text)
    {
        return new Label
        {
            Text = text,
            FontSize = 13,
            TextColor = Color.FromArgb("#475569")
        };
    }

    // ---------------------------------------------------------
    // SEARCH EVENTS
    // ---------------------------------------------------------

    private void OnSearchTextChanged(
        object? sender,
        TextChangedEventArgs e)
    {
        string searchText =
            e.NewTextValue?.Trim() ?? "";

        if (string.IsNullOrWhiteSpace(searchText))
        {
            DisplayEvents(GetDisplayedEvents());
            UpdateDashboardCounts();
            return;
        }

        var filteredEvents = GetDisplayedEvents()
            .Where(eventData =>
                GetValue(
                    eventData,
                    new[] { "name", "eventName", "title" },
                    "")
                    .Contains(
                        searchText,
                        StringComparison.OrdinalIgnoreCase)

                || GetValue(
                    eventData,
                    new[] { "location", "venue" },
                    "")
                    .Contains(
                        searchText,
                        StringComparison.OrdinalIgnoreCase)

                || GetValue(
                    eventData,
                    new[]
                    {
                        "description",
                        "details",
                        "eventDescription"
                    },
                    "")
                    .Contains(
                        searchText,
                        StringComparison.OrdinalIgnoreCase)

                || GetValue(
                    eventData,
                    new[] { "organiser", "organizer" },
                    "")
                    .Contains(
                        searchText,
                        StringComparison.OrdinalIgnoreCase))
            .ToList();

        DisplayEvents(filteredEvents);

        EventsCountLabel.Text =
            $"{filteredEvents.Count} event" +
            $"{(filteredEvents.Count == 1 ? "" : "s")}";
    }

    // ---------------------------------------------------------
    // FAVOURITES
    // ---------------------------------------------------------

    private async void OnFavouritesClicked(
        object? sender,
        EventArgs e)
    {
        _showFavoritesOnly = !_showFavoritesOnly;

        SearchEntry.Text = string.Empty;
        DisplayEvents(GetDisplayedEvents());

        EventsSectionTitle.Text = _showFavoritesOnly
            ? "My Favourite Events"
            : "All Events";

        var displayedEvents = GetDisplayedEvents();
        EventsCountLabel.Text =
            $"{displayedEvents.Count} event" +
            $"{(displayedEvents.Count == 1 ? "" : "s")}";

        FavoritesButton.Text = _showFavoritesOnly
            ? "♥  Show All Events"
            : "♥  My Favourites";
    }

    // ---------------------------------------------------------
    // FAVOURITE HELPERS
    // ---------------------------------------------------------

    private static bool GetFavorite(Dictionary<string, object> eventData)
    {
        return eventData.TryGetValue("isFavorite", out object? value)
            && value != null
            && bool.TryParse(value.ToString(), out bool result)
            && result;
    }

    private List<Dictionary<string, object>> GetDisplayedEvents()
    {
        return _showFavoritesOnly
            ? _allEvents.Where(GetFavorite).ToList()
            : _allEvents.ToList();
    }

    private async Task ToggleFavoriteAsync(
        Dictionary<string, object> eventData,
        Button favoriteButton)
    {
        try
        {
            long eventId = Convert.ToInt64(eventData["localId"]);
            LocalEvent? localEvent =
                await AppDatabase.Instance.GetEventByIdAsync(eventId);

            if (localEvent == null)
            {
                await DisplayAlertAsync(
                    "Favourite",
                    "This event is not available in local storage yet.",
                    "OK");
                return;
            }

            localEvent.IsFavorite = !localEvent.IsFavorite;
            await AppDatabase.Instance.SaveEventAsync(localEvent);
            eventData["isFavorite"] = localEvent.IsFavorite;

            favoriteButton.Text = localEvent.IsFavorite
                ? "♥  Remove Favourite"
                : "♡  Add to Favourites";
            favoriteButton.TextColor = localEvent.IsFavorite
                ? Color.FromArgb("#BE123C")
                : Color.FromArgb("#475569");
            favoriteButton.BackgroundColor = localEvent.IsFavorite
                ? Color.FromArgb("#FFF1F2")
                : Color.FromArgb("#F1F5F9");

            UpdateDashboardCounts();

            if (_showFavoritesOnly && !localEvent.IsFavorite)
                DisplayEvents(GetDisplayedEvents());

            var displayedEvents = GetDisplayedEvents();
            EventsCountLabel.Text =
                $"{displayedEvents.Count} event" +
                $"{(displayedEvents.Count == 1 ? "" : "s")}";
        }
        catch (Exception ex)
        {
            await DisplayAlertAsync("Favourite Error", ex.Message, "OK");
        }
    }

    // ---------------------------------------------------------
    // REFRESH EVENTS
    // ---------------------------------------------------------

    private async void OnRefreshClicked(
        object? sender,
        EventArgs e)
    {
        if (_isLoading || _isRefreshButtonBusy)
            return;

        _isRefreshButtonBusy = true;
        _refreshButtonOriginalColor ??= RefreshButton.BackgroundColor;

        RefreshButton.BackgroundColor = Color.FromArgb("#87CEEB");
        RefreshButton.Text = "↻  Refreshing...";
        RefreshButton.IsEnabled = false;

        try
        {
            _eventsLoaded = false;
            await LoadEventsAsync();
        }
        finally
        {
            RefreshButton.BackgroundColor = _refreshButtonOriginalColor ?? Colors.Transparent;
            RefreshButton.Text = "↻  Refresh";
            RefreshButton.IsEnabled = true;
            _isRefreshButtonBusy = false;
        }
    }

    // ---------------------------------------------------------
    // GET VALUE FROM EVENT DATA
    // ---------------------------------------------------------

    private static string GetValue(
        Dictionary<string, object> data,
        string[] keys,
        string defaultValue)
    {
        return EventModel.GetString(
            data,
            keys,
            defaultValue);
    }

    // ---------------------------------------------------------
    // CASE-INSENSITIVE DICTIONARY LOOKUP
    // ---------------------------------------------------------

    private static bool TryGetValueIgnoreCase(
        Dictionary<string, object> dictionary,
        string key,
        out object? value)
    {
        foreach (var item in dictionary)
        {
            if (string.Equals(
                item.Key,
                key,
                StringComparison.OrdinalIgnoreCase))
            {
                value = item.Value;
                return true;
            }
        }

        value = null;
        return false;
    }

    // ---------------------------------------------------------
    // READ FIRESTORE VALUE
    // ---------------------------------------------------------

    private static string ReadFirestoreValue(object value)
    {
        if (value is JsonElement json)
        {
            switch (json.ValueKind)
            {
                case JsonValueKind.String:
                    return json.GetString() ?? "";

                case JsonValueKind.Number:
                    return json.ToString();

                case JsonValueKind.True:
                    return "true";

                case JsonValueKind.False:
                    return "false";

                case JsonValueKind.Null:
                    return "";

                case JsonValueKind.Object:
                    foreach (string key in new[]
                    {
                        "stringValue",
                        "integerValue",
                        "doubleValue",
                        "booleanValue",
                        "timestampValue"
                    })
                    {
                        if (TryGetJsonPropertyIgnoreCase(
                            json,
                            key,
                            out JsonElement nested))
                        {
                            return ReadFirestoreValue(nested);
                        }
                    }

                    return json.ToString();
            }
        }

        if (value is Dictionary<string, object> dictionary)
        {
            foreach (string key in new[]
            {
                "stringValue",
                "integerValue",
                "doubleValue",
                "booleanValue",
                "timestampValue"
            })
            {
                if (TryGetValueIgnoreCase(
                    dictionary,
                    key,
                    out object? nested)
                    && nested != null)
                {
                    return ReadFirestoreValue(nested);
                }
            }
        }

        // Support Firestore Timestamp objects
        var toDateTime = value.GetType()
            .GetMethod("ToDateTime", Type.EmptyTypes);

        if (toDateTime?.Invoke(value, null) is DateTime dateTime)
        {
            return dateTime.ToLocalTime()
                .ToString("dd MMM yyyy");
        }

        return value.ToString() ?? "";
    }

    // ---------------------------------------------------------
    // JSON PROPERTY LOOKUP
    // ---------------------------------------------------------

    private static bool TryGetJsonPropertyIgnoreCase(
        JsonElement element,
        string key,
        out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(
                property.Name,
                key,
                StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    // ---------------------------------------------------------
    // FORMAT EVENT DATE
    // ---------------------------------------------------------

    private static string GetFormattedDate(string value)
    {
        if (string.IsNullOrWhiteSpace(value)
            || value == "Date not specified")
        {
            return "Date not specified";
        }

        if (DateTime.TryParse(
            value,
            out DateTime date))
        {
            return date.ToString("dd MMM yyyy");
        }

        return value;
    }
}
