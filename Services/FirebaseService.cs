using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

using EventManagerHybridApp.Models;
using Plugin.Firebase.Auth;
using Plugin.Firebase.Firestore;

namespace EventManagerHybridApp.Services;

public class FirebaseService
{
    // ---------------------------------------------------------
    // CLOUD RETRIEVAL RESULT
    // ---------------------------------------------------------

    public class CloudRetrievalResult<T>
    {
        public bool Success { get; private set; }

        public IReadOnlyList<T> Records { get; private set; }
            = Array.Empty<T>();

        public string ErrorMessage { get; private set; }
            = string.Empty;

        public int RetrievedCount => Records.Count;

        private CloudRetrievalResult(
            bool success,
            IReadOnlyList<T> records,
            string errorMessage)
        {
            Success = success;
            Records = records;
            ErrorMessage = errorMessage;
        }

        public static CloudRetrievalResult<T> Successful(
            IReadOnlyList<T> records)
        {
            return new CloudRetrievalResult<T>(
                true,
                records ?? Array.Empty<T>(),
                string.Empty);
        }

        public static CloudRetrievalResult<T> Failed(
            string errorMessage)
        {
            return new CloudRetrievalResult<T>(
                false,
                Array.Empty<T>(),
                errorMessage ?? "Cloud retrieval failed.");
        }
    }

    // ---------------------------------------------------------
    // FIREBASE STATUS
    // ---------------------------------------------------------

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

            Debug.WriteLine(
                $"Firebase authentication error: {ex}");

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
            LastError =
                $"Firestore connection failed: {ex.Message}";

            Debug.WriteLine(
                $"Firestore connection error: {ex}");

            return false;
        }
    }

    // ---------------------------------------------------------
    // GET EVENTS - RELIABLE RESULT VERSION
    // ---------------------------------------------------------

    public async Task<CloudRetrievalResult<Dictionary<string, object>>>
        GetEventsResultAsync()
    {
        LastRetrievedCount = 0;
        LastError = string.Empty;

        try
        {
            if (!await SignInAnonymouslyAsync())
            {
                return CloudRetrievalResult<Dictionary<string, object>>
                    .Failed(
                        string.IsNullOrWhiteSpace(LastError)
                            ? "Firebase authentication failed."
                            : LastError);
            }

            var snapshot = await CrossFirebaseFirestore.Current
                .GetCollection("events")
                .GetDocumentsAsync<EventFirestoreRecord>();

            if (snapshot == null || snapshot.Documents == null)
            {
                return CloudRetrievalResult<Dictionary<string, object>>
                    .Failed(
                        "Firestore returned an invalid events snapshot.");
            }

            var eventsList =
                new List<Dictionary<string, object>>();

            var documentIds = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            var localIds = new HashSet<long>();

            foreach (var document in snapshot.Documents)
            {
                if (document == null)
                {
                    return CloudRetrievalResult<Dictionary<string, object>>
                        .Failed(
                            "Firestore returned an invalid event document.");
                }

                EventFirestoreRecord record = document.Data;

                if (record == null)
                {
                    return CloudRetrievalResult<Dictionary<string, object>>
                        .Failed(
                            "An event document contains invalid data.");
                }

                string documentId =
                    record.DocumentId?.Trim() ?? string.Empty;

                if (string.IsNullOrWhiteSpace(documentId))
                {
                    return CloudRetrievalResult<Dictionary<string, object>>
                        .Failed(
                            "An event has a missing Firestore document ID.");
                }

                if (!documentIds.Add(documentId))
                {
                    return CloudRetrievalResult<Dictionary<string, object>>
                        .Failed(
                            $"Duplicate event document ID detected: {documentId}");
                }

                // Ignore soft-deleted events.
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

                if (record.LocalId <= 0)
                {
                    return CloudRetrievalResult<Dictionary<string, object>>
                        .Failed(
                            $"Event {documentId} has an invalid local ID.");
                }

                if (!localIds.Add(record.LocalId))
                {
                    return CloudRetrievalResult<Dictionary<string, object>>
                        .Failed(
                            $"Duplicate event local ID detected: {record.LocalId}");
                }

                var data = new Dictionary<string, object>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["documentId"] = documentId,
                    ["firestoreDocumentId"] = documentId,
                    ["localId"] = record.LocalId,
                    ["name"] = record.Name ?? string.Empty,
                    ["date"] = record.Date ?? string.Empty,
                    ["location"] = record.Location ?? string.Empty,
                    ["organiser"] = record.Organiser ?? string.Empty,
                    ["description"] = record.Description ?? string.Empty,
                    ["contactEmail"] = record.ContactEmail ?? string.Empty,
                    ["contactPhone"] = record.ContactPhone ?? string.Empty,
                    ["status"] = record.Status ?? string.Empty,
                    ["type"] = record.Type ?? string.Empty,
                    ["recordType"] = record.RecordType ?? string.Empty,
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

            return CloudRetrievalResult<Dictionary<string, object>>
                .Successful(eventsList);
        }
        catch (Exception ex)
        {
            LastError =
                $"Loading Firestore events failed: {ex.Message}";

            LastRetrievedCount = 0;

            Debug.WriteLine(
                $"Firestore event retrieval error: {ex}");

            return CloudRetrievalResult<Dictionary<string, object>>
                .Failed(LastError);
        }
    }

    // ---------------------------------------------------------
    // GET EVENTS - BACKWARD COMPATIBILITY
    // ---------------------------------------------------------

    public async Task<List<Dictionary<string, object>>> GetEventsAsync()
    {
        var result = await GetEventsResultAsync();

        LastError = result.ErrorMessage;
        LastRetrievedCount = result.RetrievedCount;

        return result.Success
            ? result.Records.ToList()
            : new List<Dictionary<string, object>>();
    }

    // ---------------------------------------------------------
    // GET ALL SESSIONS - RELIABLE RESULT VERSION
    // ---------------------------------------------------------
    // Retrieves the complete sessions collection ONCE.
    // SessionRepository can subsequently group sessions by event.
    // ---------------------------------------------------------

    public async Task<CloudRetrievalResult<Dictionary<string, object>>>
        GetAllSessionsResultAsync()
    {
        LastRetrievedCount = 0;
        LastError = string.Empty;

        try
        {
            if (!await SignInAnonymouslyAsync())
            {
                return CloudRetrievalResult<Dictionary<string, object>>
                    .Failed(
                        string.IsNullOrWhiteSpace(LastError)
                            ? "Firebase authentication failed."
                            : LastError);
            }

            var snapshot = await CrossFirebaseFirestore.Current
                .GetCollection("sessions")
                .GetDocumentsAsync<SessionFirestoreRecord>();

            if (snapshot == null || snapshot.Documents == null)
            {
                return CloudRetrievalResult<Dictionary<string, object>>
                    .Failed(
                        "Firestore returned an invalid sessions snapshot.");
            }

            var sessionsList =
                new List<Dictionary<string, object>>();

            var documentIds = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            var localIds = new HashSet<long>();

            foreach (var document in snapshot.Documents)
            {
                if (document == null)
                {
                    return CloudRetrievalResult<Dictionary<string, object>>
                        .Failed(
                            "Firestore returned an invalid session document.");
                }

                SessionFirestoreRecord record = document.Data;

                if (record == null)
                {
                    return CloudRetrievalResult<Dictionary<string, object>>
                        .Failed(
                            "A session document contains invalid data.");
                }

                string documentId =
                    record.DocumentId?.Trim() ?? string.Empty;

                if (string.IsNullOrWhiteSpace(documentId))
                {
                    return CloudRetrievalResult<Dictionary<string, object>>
                        .Failed(
                            "A session has a missing Firestore document ID.");
                }

                if (!documentIds.Add(documentId))
                {
                    return CloudRetrievalResult<Dictionary<string, object>>
                        .Failed(
                            $"Duplicate session document ID detected: {documentId}");
                }

                // Ignore soft-deleted sessions.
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

                if (record.LocalId <= 0)
                {
                    return CloudRetrievalResult<Dictionary<string, object>>
                        .Failed(
                            $"Session {documentId} has an invalid local ID.");
                }

                if (!localIds.Add(record.LocalId))
                {
                    return CloudRetrievalResult<Dictionary<string, object>>
                        .Failed(
                            $"Duplicate session local ID detected: {record.LocalId}");
                }

                if (record.EventId <= 0)
                {
                    return CloudRetrievalResult<Dictionary<string, object>>
                        .Failed(
                            $"Session {documentId} has an invalid event ID.");
                }

                var data = new Dictionary<string, object>(
                    StringComparer.OrdinalIgnoreCase)
                {
                    ["documentId"] = documentId,
                    ["firestoreDocumentId"] = documentId,
                    ["localId"] = record.LocalId,
                    ["id"] = record.LocalId,
                    ["name"] = record.Name ?? string.Empty,
                    ["time"] = record.Time ?? string.Empty,
                    ["speaker"] = record.Speaker ?? string.Empty,
                    ["room"] = record.Room ?? string.Empty,
                    ["type"] = record.Type ?? string.Empty,
                    ["description"] = record.Description ?? string.Empty,
                    ["eventId"] = record.EventId,
                    ["eventDocumentId"] =
                        record.EventDocumentId ?? string.Empty,
                    ["recordType"] = record.RecordType ?? string.Empty,
                    ["latitude"] = record.Latitude ?? 0d,
                    ["longitude"] = record.Longitude ?? 0d,
                    ["gpsAddress"] = record.GpsAddress ?? string.Empty,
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
                $"Firestore sessions retrieved successfully: " +
                $"{LastRetrievedCount}");

            return CloudRetrievalResult<Dictionary<string, object>>
                .Successful(sessionsList);
        }
        catch (Exception ex)
        {
            LastError =
                $"Loading Firestore sessions failed: {ex.Message}";

            LastRetrievedCount = 0;

            Debug.WriteLine(
                $"Firestore session retrieval error: {ex}");

            return CloudRetrievalResult<Dictionary<string, object>>
                .Failed(LastError);
        }
    }

    // ---------------------------------------------------------
    // GET SESSIONS FOR EVENT - RELIABLE RESULT VERSION
    // ---------------------------------------------------------
    // Uses the complete validated sessions snapshot.
    // ---------------------------------------------------------

    public async Task<CloudRetrievalResult<Dictionary<string, object>>>
        GetSessionsForEventResultAsync(long eventId)
    {
        if (eventId <= 0)
        {
            LastError = "A valid event ID is required.";

            return CloudRetrievalResult<Dictionary<string, object>>
                .Failed(LastError);
        }

        var result = await GetAllSessionsResultAsync();

        if (!result.Success)
        {
            LastError = result.ErrorMessage;

            return CloudRetrievalResult<Dictionary<string, object>>
                .Failed(result.ErrorMessage);
        }

        var sessionsForEvent = result.Records
            .Where(session =>
                session.TryGetValue("eventId", out object? value)
                && value != null
                && long.TryParse(value.ToString(), out long sessionEventId)
                && sessionEventId == eventId)
            .ToList();

        LastRetrievedCount = sessionsForEvent.Count;
        LastError = string.Empty;

        return CloudRetrievalResult<Dictionary<string, object>>
            .Successful(sessionsForEvent);
    }

    // ---------------------------------------------------------
    // GET SESSIONS FOR EVENT - BACKWARD COMPATIBILITY
    // ---------------------------------------------------------

    public async Task<List<Dictionary<string, object>>>
        GetSessionsForEventAsync(long eventId)
    {
        var result =
            await GetSessionsForEventResultAsync(eventId);

        LastError = result.ErrorMessage;
        LastRetrievedCount = result.RetrievedCount;

        return result.Success
            ? result.Records.ToList()
            : new List<Dictionary<string, object>>();
    }
}
