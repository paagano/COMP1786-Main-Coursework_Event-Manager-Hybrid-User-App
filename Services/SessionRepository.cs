using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using EventManagerHybridApp.Models.Local;

namespace EventManagerHybridApp.Services;

public class SessionRepository
{
    private readonly AppDatabase _database;
    private readonly FirebaseService _firebaseService;

    private const string LastSyncKey = "Sessions_LastSuccessfulSyncUtc";

    public SessionRepository(
        AppDatabase database,
        FirebaseService firebaseService)
    {
        _database = database;
        _firebaseService = firebaseService;
    }

    // ---------------------------------------------------------
    // LOCAL SESSIONS
    // ---------------------------------------------------------

    public async Task<List<LocalSession>> GetLocalSessionsAsync()
    {
        await _database.InitializeAsync();

        return await _database.GetAllSessionsAsync();
    }

    public async Task<List<LocalSession>> GetLocalSessionsForEventAsync(
        long eventId)
    {
        await _database.InitializeAsync();

        return await _database.GetSessionsForEventAsync(eventId);
    }

    public async Task<LocalSession?> GetLocalSessionByIdAsync(
        long sessionId)
    {
        await _database.InitializeAsync();

        return await _database.GetSessionByIdAsync(sessionId);
    }

    // ---------------------------------------------------------
    // LAST SUCCESSFUL SYNCHRONIZATION
    // ---------------------------------------------------------

    public DateTime? GetLastSuccessfulSyncUtc()
    {
        string? value = Preferences.Get(
            LastSyncKey,
            string.Empty);

        if (DateTime.TryParse(value, out DateTime result))
            return result.ToUniversalTime();

        return null;
    }

    private void RecordSuccessfulSync()
    {
        Preferences.Set(
            LastSyncKey,
            DateTime.UtcNow.ToString("O"));
    }

    // ---------------------------------------------------------
    // SYNCHRONIZE SESSIONS FOR ONE EVENT
    // ---------------------------------------------------------

    public async Task<List<LocalSession>> RefreshSessionsFromCloudAsync(
        long eventId)
    {
        await _database.InitializeAsync();

        // Retrieve explicit cloud result.
        var cloudResult =
            await _firebaseService.GetSessionsForEventResultAsync(
                eventId);

        // Never replace local sessions after failed retrieval.
        if (!cloudResult.Success)
        {
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(cloudResult.ErrorMessage)
                    ? "Session synchronization failed."
                    : cloudResult.ErrorMessage);
        }

        // Map validated cloud records.
        var localSessions = cloudResult.Records
            .Select(MapFirestoreSessionToLocal)
            .ToList();

        // Validate before modifying local cache.
        if (localSessions.Any(session =>
            session.LocalId <= 0))
        {
            throw new InvalidOperationException(
                "Cloud snapshot contains an invalid session ID.");
        }

        if (localSessions.Any(session =>
            session.EventId != eventId))
        {
            throw new InvalidOperationException(
                "Cloud snapshot contains sessions belonging " +
                "to another event.");
        }

        if (localSessions
            .GroupBy(session => session.LocalId)
            .Any(group => group.Count() > 1))
        {
            throw new InvalidOperationException(
                "Cloud snapshot contains duplicate session IDs.");
        }

        // Transactionally replace this event's cached sessions.
        await _database.ReconcileSessionsForEventAsync(
            eventId,
            localSessions);

        // Record success only after reconciliation.
        RecordSuccessfulSync();

        return await _database.GetSessionsForEventAsync(eventId);
    }

    // ---------------------------------------------------------
    // SYNCHRONIZE ALL EVENT SESSIONS
    // ---------------------------------------------------------
    // Retrieves Firestore sessions collection ONCE.
    // Failed event-level reconciliation preserves that
    // event's previously cached sessions.
    // ---------------------------------------------------------

    public async Task<int> SynchronizeAllSessionsAsync(
        IEnumerable<LocalEvent> events)
    {
        await _database.InitializeAsync();

        if (events == null)
            throw new ArgumentNullException(nameof(events));

        var activeEvents = events
            .Where(eventItem => !eventItem.Deleted)
            .ToList();

        if (activeEvents.Count == 0)
        {
            RecordSuccessfulSync();
            return 0;
        }

        // -----------------------------------------------------
        // STEP 1: Retrieve complete sessions snapshot once.
        // -----------------------------------------------------

        var cloudResult =
            await _firebaseService.GetAllSessionsResultAsync();

        // A failed snapshot must not modify any cached sessions.
        if (!cloudResult.Success)
        {
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(cloudResult.ErrorMessage)
                    ? "Session synchronization failed."
                    : cloudResult.ErrorMessage);
        }

        // -----------------------------------------------------
        // STEP 2: Map and group cloud sessions by event.
        // -----------------------------------------------------

        var allCloudSessions = cloudResult.Records
            .Select(MapFirestoreSessionToLocal)
            .ToList();

        if (allCloudSessions.Any(session =>
            session.LocalId <= 0 || session.EventId <= 0))
        {
            throw new InvalidOperationException(
                "Cloud snapshot contains invalid session IDs.");
        }

        if (allCloudSessions
            .GroupBy(session => session.LocalId)
            .Any(group => group.Count() > 1))
        {
            throw new InvalidOperationException(
                "Cloud snapshot contains duplicate session IDs.");
        }

        var sessionsByEvent = allCloudSessions
            .GroupBy(session => session.EventId)
            .ToDictionary(
                group => group.Key,
                group => group.ToList());

        // -----------------------------------------------------
        // STEP 3: Reconcile each active event.
        // -----------------------------------------------------

        int successfulEvents = 0;
        int failedEvents = 0;

        foreach (LocalEvent eventItem in activeEvents)
        {
            try
            {
                // Empty list is authoritative ONLY because
                // the complete cloud snapshot succeeded.
                List<LocalSession> eventSessions =
                    sessionsByEvent.TryGetValue(
                        eventItem.LocalId,
                        out List<LocalSession>? groupedSessions)
                        ? groupedSessions
                        : new List<LocalSession>();

                if (eventSessions.Any(session =>
                    session.EventId != eventItem.LocalId))
                {
                    throw new InvalidOperationException(
                        "Session event ID mismatch.");
                }

                await _database.ReconcileSessionsForEventAsync(
                    eventItem.LocalId,
                    eventSessions);

                successfulEvents++;
            }
            catch (Exception ex)
            {
                // Preserve previously cached sessions for
                // this event when its reconciliation fails.
                failedEvents++;

                System.Diagnostics.Debug.WriteLine(
                    $"Session reconciliation failed for event " +
                    $"{eventItem.LocalId}: {ex.Message}");
            }
        }

        // -----------------------------------------------------
        // STEP 4: Record synchronization status.
        // -----------------------------------------------------

        if (successfulEvents > 0)
            RecordSuccessfulSync();

        System.Diagnostics.Debug.WriteLine(
            $"Session synchronization completed. " +
            $"Successful events: {successfulEvents}, " +
            $"Failed events: {failedEvents}");

        return successfulEvents;
    }

    // ---------------------------------------------------------
    // GET SESSIONS - ONLINE / OFFLINE
    // ---------------------------------------------------------

    public async Task<List<LocalSession>> GetSessionsForEventAsync(
        long eventId,
        bool refreshFromCloud = true)
    {
        await _database.InitializeAsync();

        if (refreshFromCloud)
        {
            try
            {
                return await RefreshSessionsFromCloudAsync(eventId);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Session synchronization failed: {ex.Message}");
            }
        }

        // Preserve offline/local cache fallback.
        return await GetLocalSessionsForEventAsync(eventId);
    }

    // ---------------------------------------------------------
    // FIRESTORE SESSION MAPPING
    // ---------------------------------------------------------

    private static LocalSession MapFirestoreSessionToLocal(
        Dictionary<string, object> data)
    {
        return new LocalSession
        {
            LocalId = GetLong(data, "localId"),

            FirestoreDocumentId =
                GetString(data, "firestoreDocumentId"),

            EventId = GetLong(data, "eventId"),

            EventDocumentId =
                GetString(data, "eventDocumentId"),

            Name = GetString(data, "name"),
            Time = GetString(data, "time"),
            Speaker = GetString(data, "speaker"),
            Room = GetString(data, "room"),
            Type = GetString(data, "type"),
            Description = GetString(data, "description"),

            Latitude = GetDouble(data, "latitude"),
            Longitude = GetDouble(data, "longitude"),

            GpsAddress = GetString(data, "gpsAddress"),

            RecordType = GetString(data, "recordType"),
            Deleted = GetBool(data, "deleted"),

            LastSyncedUtc = DateTime.UtcNow
        };
    }

    // ---------------------------------------------------------
    // FIELD CONVERSION
    // ---------------------------------------------------------

    private static string GetString(
        Dictionary<string, object> data,
        string key)
    {
        if (!data.TryGetValue(key, out object? value)
            || value == null)
        {
            return string.Empty;
        }

        return value.ToString() ?? string.Empty;
    }

    private static long GetLong(
        Dictionary<string, object> data,
        string key)
    {
        if (!data.TryGetValue(key, out object? value)
            || value == null)
        {
            return 0;
        }

        try
        {
            return Convert.ToInt64(value);
        }
        catch
        {
            return 0;
        }
    }

    private static double GetDouble(
        Dictionary<string, object> data,
        string key)
    {
        if (!data.TryGetValue(key, out object? value)
            || value == null)
        {
            return 0;
        }

        try
        {
            return Convert.ToDouble(value);
        }
        catch
        {
            return 0;
        }
    }

    private static bool GetBool(
        Dictionary<string, object> data,
        string key)
    {
        if (!data.TryGetValue(key, out object? value)
            || value == null)
        {
            return false;
        }

        try
        {
            return Convert.ToBoolean(value);
        }
        catch
        {
            return false;
        }
    }
}
