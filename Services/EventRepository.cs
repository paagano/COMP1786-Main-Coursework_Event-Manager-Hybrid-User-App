using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using EventManagerHybridApp.Models;
using EventManagerHybridApp.Models.Local;

namespace EventManagerHybridApp.Services;

public class EventRepository
{
    private readonly AppDatabase _database;
    private readonly FirebaseService _firebaseService;

    private const string LastSyncKey = "Events_LastSuccessfulSyncUtc";

    public EventRepository(
        AppDatabase database,
        FirebaseService firebaseService)
    {
        _database = database;
        _firebaseService = firebaseService;
    }

    // ---------------------------------------------------------
    // LOCAL EVENTS
    // ---------------------------------------------------------

    public async Task<List<LocalEvent>> GetLocalEventsAsync()
    {
        await _database.InitializeAsync();
        return await _database.GetAllEventsAsync();
    }

    public async Task<LocalEvent?> GetLocalEventByIdAsync(long eventId)
    {
        await _database.InitializeAsync();
        return await _database.GetEventByIdAsync(eventId);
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
    // SYNCHRONIZE EVENTS FROM FIRESTORE
    // ---------------------------------------------------------

    public async Task<List<LocalEvent>> RefreshEventsFromCloudAsync()
    {
        await _database.InitializeAsync();

        // Keep local favourite selections.
        var existingLocalEvents =
            await _database.GetAllEventsAsync();

        var existingFavorites = existingLocalEvents
            .ToDictionary(
                eventItem => eventItem.LocalId,
                eventItem => eventItem.IsFavorite);

        // Retrieve the complete cloud response.
        var cloudEvents =
            await _firebaseService.GetEventsAsync();

        // Do not update local data when Firebase reports failure.
        if (!string.IsNullOrWhiteSpace(_firebaseService.LastError))
        {
            throw new InvalidOperationException(
                _firebaseService.LastError);
        }

        var localEvents = cloudEvents
            .Select(MapFirestoreEventToLocal)
            .Where(eventItem => eventItem.LocalId > 0)
            .ToList();

        // Prevent duplicate local IDs from corrupting the snapshot.
        if (localEvents
            .GroupBy(eventItem => eventItem.LocalId)
            .Any(group => group.Count() > 1))
        {
            throw new InvalidOperationException(
                "Firestore returned duplicate event IDs.");
        }

        // Preserve locally stored favourites.
        foreach (LocalEvent eventItem in localEvents)
        {
            eventItem.IsFavorite =
                existingFavorites.TryGetValue(
                    eventItem.LocalId,
                    out bool favorite)
                    && favorite;
        }

        // Update downloaded records transactionally.
        await _database.SaveEventsAsync(localEvents);

        // Record successful synchronization only after saving.
        RecordSuccessfulSync();

        return await _database.GetAllEventsAsync();
    }

    // ---------------------------------------------------------
    // GET EVENTS - ONLINE / OFFLINE
    // ---------------------------------------------------------

    public async Task<List<LocalEvent>> GetEventsAsync(
        bool refreshFromCloud = true)
    {
        await _database.InitializeAsync();

        if (refreshFromCloud)
        {
            try
            {
                return await RefreshEventsFromCloudAsync();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"Event synchronization failed: {ex.Message}");
            }
        }

        return await GetLocalEventsAsync();
    }

    // ---------------------------------------------------------
    // MAP FIRESTORE EVENT
    // ---------------------------------------------------------

    private static LocalEvent MapFirestoreEventToLocal(
        Dictionary<string, object> data)
    {
        return new LocalEvent
        {
            LocalId = GetLong(data, "localId"),

            FirestoreDocumentId =
                GetString(data, "firestoreDocumentId"),

            Name = GetString(data, "name"),
            Date = GetString(data, "date"),
            Location = GetString(data, "location"),
            Organiser = GetString(data, "organiser"),
            Description = GetString(data, "description"),
            ContactEmail = GetString(data, "contactEmail"),
            ContactPhone = GetString(data, "contactPhone"),
            Status = GetString(data, "status"),
            Type = GetString(data, "type"),
            RecordType = GetString(data, "recordType"),
            Deleted = GetBool(data, "deleted"),

            IsFavorite = false,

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
            return string.Empty;

        return value.ToString()?.Trim() ?? string.Empty;
    }

    private static long GetLong(
        Dictionary<string, object> data,
        string key)
    {
        if (data.TryGetValue(key, out object? value)
            && value != null
            && long.TryParse(value.ToString(), out long result))
            return result;

        return 0;
    }

    private static bool GetBool(
        Dictionary<string, object> data,
        string key)
    {
        if (data.TryGetValue(key, out object? value)
            && value != null
            && bool.TryParse(value.ToString(), out bool result))
            return result;

        return false;
    }
}
