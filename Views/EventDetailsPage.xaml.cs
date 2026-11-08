using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using Microsoft.Maui.Controls;
using EventManagerHybridApp.Models;
using EventManagerHybridApp.Services;

namespace EventManagerHybridApp.Views;

public partial class EventDetailsPage : ContentPage, IQueryAttributable
{
    private readonly Dictionary<string, object> _eventData = new();
    private OfflineModeService? _offlineModeService;

    public EventDetailsPage()
    {
        InitializeComponent();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        _offlineModeService =
            Application.Current?.Handler?.MauiContext?.Services
                .GetService(typeof(OfflineModeService))
                as OfflineModeService;

        LoadEventDetails();
    }

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("EventData", out object? value)
            && value is Dictionary<string, object> eventData)
        {
            _eventData.Clear();

            foreach (var item in eventData)
                _eventData[item.Key] = item.Value;

            LoadEventDetails();
        }
    }

    private void LoadEventDetails()
    {
        if (_eventData.Count == 0)
            return;

        EventNameLabel.Text = GetValue(
            new[] { "name", "eventName", "title", "event_name" },
            "Untitled Event");

        EventStatusLabel.Text = "Status: " + GetValue(
            new[] { "status", "eventStatus" },
            "Published");

        DescriptionLabel.Text = GetValue(
            new[] { "description", "details", "eventDescription" },
            "No description available.");

        DateLabel.Text = GetFormattedDate(
            new[] { "date", "eventDate", "startDate", "event_date" },
            "Date not specified");

        LocationLabel.Text = GetValue(
            new[] { "location", "venue", "eventLocation", "event_location" },
            "Location not specified");

        OrganiserLabel.Text = GetValue(
            new[]
            {
                "organiser",
                "organizer",
                "organiserName",
                "organizerName",
                "createdBy"
            },
            "Organiser not specified");

        EmailLabel.Text = GetValue(
            new[] { "contactEmail", "email" },
            "Not provided");

        PhoneLabel.Text = GetValue(
            new[] { "contactPhone", "phone" },
            "Not provided");
    }

    private string GetValue(string[] keys, string defaultValue)
    {
        object? value = FindValue(_eventData, keys);

        if (value == null)
            return defaultValue;

        string result = ReadValue(value).Trim();

        return string.IsNullOrWhiteSpace(result)
            ? defaultValue
            : result;
    }

    private static object? FindValue(
        Dictionary<string, object> data,
        string[] keys)
    {
        return EventModel.FindValue(data, keys);
    }

    private static string ReadValue(object value)
    {
        if (value is JsonElement json)
        {
            switch (json.ValueKind)
            {
                case JsonValueKind.String:
                    return json.GetString() ?? string.Empty;

                case JsonValueKind.Number:
                    return json.ToString();

                case JsonValueKind.True:
                    return "True";

                case JsonValueKind.False:
                    return "False";

                case JsonValueKind.Null:
                case JsonValueKind.Undefined:
                    return string.Empty;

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
                                json, key, out JsonElement nested))
                        {
                            return ReadValue(nested);
                        }
                    }

                    return json.ToString();

                case JsonValueKind.Array:
                    return json.ToString();

                default:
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
                if (TryGetDictionaryValueIgnoreCase(
                        dictionary, key, out object? nested)
                    && nested != null)
                {
                    return ReadValue(nested);
                }
            }
        }

        var toDateTime = value.GetType()
            .GetMethod("ToDateTime", Type.EmptyTypes);

        if (toDateTime?.Invoke(value, null) is DateTime dateTime)
        {
            return dateTime.ToLocalTime()
                .ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        }

        return value.ToString() ?? string.Empty;
    }

    private string GetFormattedDate(
        string[] keys,
        string defaultValue)
    {
        object? value = FindValue(_eventData, keys);

        if (value == null)
            return defaultValue;

        if (value is DateTime dateTime)
        {
            return dateTime.ToLocalTime()
                .ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        }

        string text = ReadValue(value).Trim();

        if (DateTime.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out DateTime parsedDate))
        {
            return parsedDate.ToLocalTime()
                .ToString("dd MMM yyyy", CultureInfo.InvariantCulture);
        }

        if (DateTime.TryParseExact(
                text,
                new[] { "dd/MM/yyyy", "d/M/yyyy" },
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out parsedDate))
        {
            return parsedDate.ToString(
                "dd MMM yyyy",
                CultureInfo.InvariantCulture);
        }

        return string.IsNullOrWhiteSpace(text)
            ? defaultValue
            : text;
    }

    private static bool TryGetJsonPropertyIgnoreCase(
        JsonElement json,
        string key,
        out JsonElement value)
    {
        foreach (var property in json.EnumerateObject())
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

    private static bool TryGetDictionaryValueIgnoreCase(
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
    // VIEW EVENT SESSIONS
    // ---------------------------------------------------------

    private async void OnViewSessionsClicked(object sender, EventArgs e)
    {
        try
        {
            object? eventIdValue = FindValue(
                _eventData,
                new[] { "localId", "eventId", "id" });

            if (eventIdValue == null)
            {
                await DisplayAlert(
                    "Sessions",
                    "Unable to identify the selected event.",
                    "OK");

                return;
            }

            string eventIdText = ReadValue(eventIdValue);

            if (!long.TryParse(
                    eventIdText,
                    NumberStyles.Integer,
                    CultureInfo.InvariantCulture,
                    out long eventId))
            {
                await DisplayAlert(
                    "Sessions",
                    "The selected event has an invalid ID.",
                    "OK");

                return;
            }

            await Shell.Current.GoToAsync(
                nameof(SessionsPage),
                true,
                new Dictionary<string, object>
                {
                    ["EventId"] = eventId,
                    ["EventName"] = EventNameLabel.Text ?? "Event Sessions"
                });
        }
        catch (Exception ex)
        {
            await DisplayAlert(
                "Navigation Error",
                $"Unable to open sessions: {ex.Message}",
                "OK");
        }
    }

    // ---------------------------------------------------------
    // VIEW EVENT PHOTOS
    // ---------------------------------------------------------

    private async void OnViewPhotosClicked(object sender, EventArgs e)
    {
        try
        {
            object? eventIdValue = FindValue(
                _eventData,
                new[] { "localId", "eventId", "id" });

            if (eventIdValue == null)
            {
                await DisplayAlert(
                    "Event Photos",
                    "Unable to identify the selected event.",
                    "OK");

                return;
            }

            string eventId = ReadValue(eventIdValue);

            if (string.IsNullOrWhiteSpace(eventId))
            {
                await DisplayAlert(
                    "Event Photos",
                    "The selected event has an invalid ID.",
                    "OK");

                return;
            }

            await Shell.Current.GoToAsync(
                nameof(EventGalleryPage),
                true,
                new Dictionary<string, object>
                {
                    ["EventId"] = eventId,
                    ["EventName"] = EventNameLabel.Text ?? "Event Photos"
                });
        }
        catch (Exception ex)
        {
            await DisplayAlert(
                "Navigation Error",
                $"Unable to open event photos: {ex.Message}",
                "OK");
        }
    }

    // ---------------------------------------------------------
    // BACK NAVIGATION
    // ---------------------------------------------------------

    private async void OnBackClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync("..");
    }
}
