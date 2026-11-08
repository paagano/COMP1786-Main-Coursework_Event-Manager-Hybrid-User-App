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
        string? value = Preferences.Get(LastSyncKey, string.Empty);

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

        var cloudSessions =
            await _firebaseService.GetSessionsForEventAsync(eventId);

        if (!string.IsNullOrWhiteSpace(_firebaseService.LastError))
        {
            throw new InvalidOperationException(
                _firebaseService.LastError);
        }

        var localSessions = cloudSessions
            .Select(MapFirestoreSessionToLocal)
            .Where(session => session.LocalId > 0)
            .ToList();

        // Verify that all returned sessions belong to this event.
        if (localSessions.Any(session => session.EventId != eventId))
        {
            throw new InvalidOperationException(
                "Firestore returned sessions belonging to another event.");
        }

        if (localSessions
            .GroupBy(session => session.LocalId)
            .Any(group => group.Count() > 1))
        {
            throw new InvalidOperationException(
                "Firestore returned duplicate session IDs.");
        }

        // Replace this event's cache only after successful retrieval.
        await _database.ReplaceSessionsForEventAsync(
            eventId,
            localSessions);

        RecordSuccessfulSync();

        return await _database.GetSessionsForEventAsync(eventId);
    }

    // ---------------------------------------------------------
    // SYNCHRONIZE ALL EVENT SESSIONS
    // ---------------------------------------------------------

    public async Task<int> SynchronizeAllSessionsAsync(
        IEnumerable<LocalEvent> events)
    {
        await _database.InitializeAsync();

        int successfulEvents = 0;

        foreach (LocalEvent eventItem in events)
        {
            // Do not synchronize sessions for deleted events.
            if (eventItem.Deleted)
                continue;

            try
            {
                await RefreshSessionsFromCloudAsync(
                    eventItem.LocalId);

                successfulEvents++;
            }
            catch (Exception ex)
            {
                // Preserve cached sessions for failed event requests.
                System.Diagnostics.Debug.WriteLine(
                    $"Session sync failed for event " +
                    $"{eventItem.LocalId}: {ex.Message}");
            }
        }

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
                GetString(data, "documentId"),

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
        if (!data.TryGetValue(key, out var value) || value == null)
            return string.Empty;

        return value.ToString() ?? string.Empty;
    }

    private static long GetLong(
        Dictionary<string, object> data,
        string key)
    {
        if (!data.TryGetValue(key, out var value) || value == null)
            return 0;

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
        if (!data.TryGetValue(key, out var value) || value == null)
            return 0;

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
        if (!data.TryGetValue(key, out var value) || value == null)
            return false;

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
