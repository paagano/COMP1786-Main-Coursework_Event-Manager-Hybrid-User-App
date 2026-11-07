using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

using EventManagerHybridApp.Services;
using EventManagerHybridApp.Models;
using EventManagerHybridApp.Views;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Shapes;

namespace EventManagerHybridApp;

public partial class MainPage : ContentPage
{
    private FirebaseService? _firebaseService;

    private List<Dictionary<string, object>> _allEvents = new();

    private bool _eventsLoaded;
    private bool _isLoading;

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

        if (_firebaseService == null)
        {
            _firebaseService = Application.Current?
                .Handler?
                .MauiContext?
                .Services?
                .GetService<FirebaseService>();
        }

        if (!_eventsLoaded)
        {
            await LoadEventsAsync();
        }
    }

    // ---------------------------------------------------------
    // LOAD EVENTS
    // ---------------------------------------------------------

    private async Task LoadEventsAsync()
    {
        if (_isLoading)
            return;

        _isLoading = true;

        try
        {
            if (_firebaseService == null)
            {
                await DisplayAlert(
                    "Firebase Connection Error",
                    "FirebaseService could not be resolved.",
                    "OK");

                return;
            }

            var events = await _firebaseService.GetEventsAsync();

            if (!string.IsNullOrWhiteSpace(_firebaseService.LastError))
            {
                await DisplayAlert(
                    "Firebase Diagnostic",
                    _firebaseService.LastError,
                    "OK");
            }

            _allEvents = events ?? new();

            _eventsLoaded = true;

            UpdateDashboardCounts();

            DisplayEvents(_allEvents);
        }
        catch (Exception ex)
        {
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
    // DASHBOARD COUNTS
    // ---------------------------------------------------------

    private void UpdateDashboardCounts()
    {
        TotalEventsLabel.Text = _allEvents.Count.ToString();

        EventsCountLabel.Text =
            $"{_allEvents.Count} event{(_allEvents.Count == 1 ? "" : "s")}";
    }

    // ---------------------------------------------------------
    // DISPLAY EVENT CARDS
    // ---------------------------------------------------------

    private void DisplayEvents(
        List<Dictionary<string, object>> events)
    {
        EventsContainer.Children.Clear();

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
                        HorizontalOptions = LayoutOptions.Center
                    },

                    new Label
                    {
                        Text = "No events available",
                        FontSize = 16,
                        FontAttributes = FontAttributes.Bold,
                        TextColor = Color.FromArgb("#1E293B"),
                        HorizontalOptions = LayoutOptions.Center
                    },

                    new Label
                    {
                        Text = "Published events will appear here.",
                        FontSize = 13,
                        TextColor = Color.FromArgb("#64748B"),
                        HorizontalOptions = LayoutOptions.Center
                    }
                }
            };

            EventsContainer.Children.Add(emptyCard);
            return;
        }

        foreach (var eventData in events)
        {
            EventsContainer.Children.Add(CreateEventCard(eventData));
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
            new[] { "organiser", "organizer", "organiserName", "createdBy" },
            "Organiser not specified");

        string description = GetValue(
            eventData,
            new[] { "description", "details", "eventDescription" },
            "No description available.");

        string status = GetValue(
            eventData,
            new[] { "status", "eventStatus" },
            "Published");

        // Card without dependency on CardStyle resource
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

        // Event banner
        var banner = new Border
        {
            BackgroundColor = Color.FromArgb("#DBEAFE"),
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

        layout.Children.Add(banner);

        // Event name
        layout.Children.Add(new Label
        {
            Text = name,
            FontSize = 18,
            FontAttributes = FontAttributes.Bold,
            TextColor = Color.FromArgb("#1E293B")
        });

        // Description
        layout.Children.Add(new Label
        {
            Text = description,
            FontSize = 13,
            TextColor = Color.FromArgb("#64748B"),
            MaxLines = 3
        });

        // Date
        layout.Children.Add(CreateInfoLabel($"📅  {date}"));

        // Location
        layout.Children.Add(CreateInfoLabel($"📍  {location}"));

        // Organiser
        layout.Children.Add(CreateInfoLabel($"👤  {organiser}"));

        // Status
        layout.Children.Add(new Label
        {
            Text = $"Status: {status}",
            FontSize = 12,
            FontAttributes = FontAttributes.Bold,
            TextColor = Color.FromArgb("#0F766E")
        });

        card.Content = layout;

        // Navigate to Event Details on tap
        var tapGesture = new TapGestureRecognizer();

        tapGesture.Tapped += async (sender, e) =>
        {
            await OpenEventDetailsAsync(eventData);
        };

        card.GestureRecognizers.Add(tapGesture);

        return card;
    }

    // ---------------------------------------------------------
    // OPEN EVENT DETAILS
    // ---------------------------------------------------------

    private async Task OpenEventDetailsAsync(
        Dictionary<string, object> eventData)
    {
        await Navigation.PushAsync(
            new EventDetailsPage(eventData));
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
        string searchText = e.NewTextValue?.Trim() ?? "";

        if (string.IsNullOrWhiteSpace(searchText))
        {
            DisplayEvents(_allEvents);
            UpdateDashboardCounts();
            return;
        }

        var filteredEvents = _allEvents
            .Where(eventData =>
                GetValue(
                    eventData,
                    new[] { "name", "eventName", "title" },
                    "")
                    .Contains(searchText, StringComparison.OrdinalIgnoreCase)

                || GetValue(
                    eventData,
                    new[] { "location", "venue" },
                    "")
                    .Contains(searchText, StringComparison.OrdinalIgnoreCase)

                || GetValue(
                    eventData,
                    new[] { "description", "details" },
                    "")
                    .Contains(searchText, StringComparison.OrdinalIgnoreCase)

                || GetValue(
                    eventData,
                    new[] { "organiser", "organizer" },
                    "")
                    .Contains(searchText, StringComparison.OrdinalIgnoreCase))
            .ToList();

        DisplayEvents(filteredEvents);

        EventsCountLabel.Text =
            $"{filteredEvents.Count} event{(filteredEvents.Count == 1 ? "" : "s")}";
    }

    // ---------------------------------------------------------
    // FAVOURITES
    // ---------------------------------------------------------

    private async void OnFavouritesClicked(
        object? sender,
        EventArgs e)
    {
        await DisplayAlert(
            "My Favourites",
            "Your favourite events feature will be implemented next.",
            "OK");
    }

    // ---------------------------------------------------------
    // REFRESH EVENTS
    // ---------------------------------------------------------

    private async void OnRefreshClicked(
        object? sender,
        EventArgs e)
    {
        _eventsLoaded = false;
        await LoadEventsAsync();
    }

    // ---------------------------------------------------------
    // GET VALUE FROM EVENT DATA
    // ---------------------------------------------------------

    private static string GetValue(
        Dictionary<string, object> data,
        string[] keys,
        string defaultValue)
    {
        return EventModel.GetString(data, keys, defaultValue);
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

        if (DateTime.TryParse(value, out DateTime date))
        {
            return date.ToString("dd MMM yyyy");
        }

        return value;
    }
}
