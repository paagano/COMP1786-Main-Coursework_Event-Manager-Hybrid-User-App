using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using EventManagerHybridApp.Models;
using Plugin.Firebase.Auth;
using Plugin.Firebase.Firestore;

namespace EventManagerHybridApp.Services;

public class FirebaseService
{
    public bool IsAuthenticated =>
        CrossFirebaseAuth.Current.CurrentUser != null;

    public string LastError { get; private set; } = string.Empty;

    public int LastRetrievedCount { get; private set; }

    // ---------------------------------------------------------
    // ANONYMOUS AUTHENTICATION
    // ---------------------------------------------------------

    public async Task<bool> SignInAnonymouslyAsync()
    {
        try
        {
            if (CrossFirebaseAuth.Current.CurrentUser != null)
            {
                LastError = string.Empty;
                return true;
            }

            await CrossFirebaseAuth.Current.SignInAnonymouslyAsync();

            bool authenticated =
                CrossFirebaseAuth.Current.CurrentUser != null;

            LastError = authenticated
                ? string.Empty
                : "Anonymous authentication failed.";

            return authenticated;
        }
        catch (Exception ex)
        {
            LastError = $"Authentication failed: {ex.Message}";
            Debug.WriteLine($"Firebase authentication error: {ex}");

            return false;
        }
    }

    // ---------------------------------------------------------
    // FIRESTORE CONNECTION TEST
    // ---------------------------------------------------------

    public async Task<bool> TestFirestoreConnectionAsync()
    {
        try
        {
            if (!await SignInAnonymouslyAsync())
                return false;

            await CrossFirebaseFirestore.Current
                .GetCollection("events")
                .GetDocumentsAsync<EventFirestoreRecord>();

            LastError = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            LastError = $"Firestore connection failed: {ex.Message}";
            Debug.WriteLine($"Firestore connection error: {ex}");

            return false;
        }
    }

    // ---------------------------------------------------------
    // GET EVENTS
    // ---------------------------------------------------------

    public async Task<List<Dictionary<string, object>>> GetEventsAsync()
    {
        var eventsList =
            new List<Dictionary<string, object>>();

        LastRetrievedCount = 0;
        LastError = string.Empty;

        try
        {
            if (!await SignInAnonymouslyAsync())
            {
                LastError = string.IsNullOrWhiteSpace(LastError)
                    ? "Firebase authentication failed."
                    : LastError;

                return eventsList;
            }

            var snapshot = await CrossFirebaseFirestore.Current
                .GetCollection("events")
                .GetDocumentsAsync<EventFirestoreRecord>();

            foreach (var document in snapshot.Documents)
            {
                EventFirestoreRecord record = document.Data;

                if (record == null)
                    continue;

                // Ignore deleted events.
                if (record.Deleted)
                    continue;

                // Ignore non-event records.
                if (!string.IsNullOrWhiteSpace(record.RecordType)
                    && !string.Equals(
                        record.RecordType,
                        "event",
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var data = new Dictionary<string, object>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["documentId"] = record.DocumentId,
                    ["firestoreDocumentId"] = record.DocumentId,
                    ["localId"] = record.LocalId,
                    ["name"] = record.Name,
                    ["date"] = record.Date,
                    ["location"] = record.Location,
                    ["organiser"] = record.Organiser,
                    ["description"] = record.Description,
                    ["contactEmail"] = record.ContactEmail,
                    ["contactPhone"] = record.ContactPhone,
                    ["status"] = record.Status,
                    ["type"] = record.Type,
                    ["recordType"] = record.RecordType,
                    ["deleted"] = record.Deleted
                };

                Debug.WriteLine(
                    $"FIRESTORE EVENT: {record.Name} | " +
                    $"{record.Date} | {record.Location}");

                eventsList.Add(data);
            }

            LastRetrievedCount = eventsList.Count;

            Debug.WriteLine(
                $"Firestore events retrieved successfully: " +
                $"{LastRetrievedCount}");
        }
        catch (Exception ex)
        {
            LastError = $"Loading Firestore events failed: {ex.Message}";
            LastRetrievedCount = 0;

            Debug.WriteLine($"Firestore retrieval error: {ex}");
        }

        return eventsList;
    }

    // ---------------------------------------------------------
    // GET SESSIONS FOR A SPECIFIC EVENT
    // ---------------------------------------------------------

    public async Task<List<Dictionary<string, object>>> GetSessionsForEventAsync(
        long eventId)
    {
        var sessionsList =
            new List<Dictionary<string, object>>();

        LastRetrievedCount = 0;
        LastError = string.Empty;

        try
        {
            // Ensure Firebase authentication.
            if (!await SignInAnonymouslyAsync())
            {
                LastError = string.IsNullOrWhiteSpace(LastError)
                    ? "Firebase authentication failed."
                    : LastError;

                return sessionsList;
            }

            // Retrieve session documents using the typed Firestore model.
            var snapshot = await CrossFirebaseFirestore.Current
                .GetCollection("sessions")
                .GetDocumentsAsync<SessionFirestoreRecord>();

            foreach (var document in snapshot.Documents)
            {
                SessionFirestoreRecord record = document.Data;

                if (record == null)
                    continue;

                // Ignore deleted sessions.
                if (record.Deleted)
                    continue;

                // Ignore non-session records.
                if (!string.IsNullOrWhiteSpace(record.RecordType)
                    && !string.Equals(
                        record.RecordType,
                        "session",
                        StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                // Only include sessions belonging to the selected event.
                if (record.EventId != eventId)
                    continue;

                var data = new Dictionary<string, object>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["documentId"] = record.DocumentId,
                    ["firestoreDocumentId"] = record.DocumentId,
                    ["localId"] = record.LocalId,
                    ["id"] = record.LocalId,
                    ["name"] = record.Name,
                    ["time"] = record.Time,
                    ["speaker"] = record.Speaker,
                    ["room"] = record.Room,
                    ["type"] = record.Type,
                    ["description"] = record.Description,
                    ["eventId"] = record.EventId,
                    ["eventDocumentId"] = record.EventDocumentId ?? string.Empty,
                    ["recordType"] = record.RecordType,
                    ["latitude"] = record.Latitude ?? 0d,
                    ["longitude"] = record.Longitude ?? 0d,
                    ["gpsAddress"] = record.GpsAddress,
                    ["deleted"] = record.Deleted
                };

                Debug.WriteLine(
                    $"FIRESTORE SESSION: {record.Name} | " +
                    $"Event ID: {record.EventId} | " +
                    $"Time: {record.Time}");

                sessionsList.Add(data);
            }

            LastRetrievedCount = sessionsList.Count;

            Debug.WriteLine(
                $"Firestore sessions retrieved for Event ID {eventId}: " +
                $"{LastRetrievedCount}");
        }
        catch (Exception ex)
        {
            LastError =
                $"Loading Firestore sessions failed: {ex.Message}";

            LastRetrievedCount = 0;

            Debug.WriteLine(
                $"Firestore session retrieval error: {ex}");
        }

        return sessionsList;
    }
}
