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
    // SYNCHRONIZE EVENTS FROM FIRESTORE
    // ---------------------------------------------------------

    public async Task<List<LocalEvent>> RefreshEventsFromCloudAsync()
    {
        await _database.InitializeAsync();

        // -----------------------------------------------------
        // STEP 1: Retrieve explicit cloud result.
        // -----------------------------------------------------

        var cloudResult =
            await _firebaseService.GetEventsResultAsync();

        // Failed retrieval must NEVER modify local records.
        if (!cloudResult.Success)
        {
            throw new InvalidOperationException(
                string.IsNullOrWhiteSpace(cloudResult.ErrorMessage)
                    ? "Event synchronization failed."
                    : cloudResult.ErrorMessage);
        }

        // -----------------------------------------------------
        // STEP 2: Map validated cloud records.
        // -----------------------------------------------------

        var localEvents = cloudResult.Records
            .Select(MapFirestoreEventToLocal)
            .ToList();

        // Defensive validation before reconciliation.
        if (localEvents.Any(eventItem => eventItem.LocalId <= 0))
        {
            throw new InvalidOperationException(
                "Cloud snapshot contains an invalid event ID.");
        }

        if (localEvents
            .GroupBy(eventItem => eventItem.LocalId)
            .Any(group => group.Count() > 1))
        {
            throw new InvalidOperationException(
                "Cloud snapshot contains duplicate event IDs.");
        }

        // -----------------------------------------------------
        // STEP 3: Reconcile local cache transactionally.
        // -----------------------------------------------------
        // AppDatabase preserves favourites and removes stale
        // events only after this successful cloud retrieval.
        // -----------------------------------------------------

        await _database.ReconcileEventsAsync(localEvents);

        // -----------------------------------------------------
        // STEP 4: Record successful synchronization.
        // -----------------------------------------------------

        RecordSuccessfulSync();

        // -----------------------------------------------------
        // STEP 5: Return refreshed local cache.
        // -----------------------------------------------------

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

        // Preserve cached events if cloud retrieval fails.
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
        {
            return string.Empty;
        }

        return value.ToString()?.Trim() ?? string.Empty;
    }

    private static long GetLong(
        Dictionary<string, object> data,
        string key)
    {
        if (data.TryGetValue(key, out object? value)
            && value != null
            && long.TryParse(value.ToString(), out long result))
        {
            return result;
        }

        return 0;
    }

    private static bool GetBool(
        Dictionary<string, object> data,
        string key)
    {
        if (data.TryGetValue(key, out object? value)
            && value != null
            && bool.TryParse(value.ToString(), out bool result))
        {
            return result;
        }

        return false;
    }
}
