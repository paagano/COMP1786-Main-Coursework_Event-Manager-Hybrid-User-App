using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Linq;

using SQLite;
using EventManagerHybridApp.Models.Local;

namespace EventManagerHybridApp.Services;

public class AppDatabase
{
    private static readonly Lazy<AppDatabase> _instance =
        new(() => new AppDatabase());

    public static AppDatabase Instance => _instance.Value;

    private readonly SQLiteAsyncConnection _database;

    private readonly SemaphoreSlim _initializationLock =
        new SemaphoreSlim(1, 1);

    private bool _isInitialized;

    // ---------------------------------------------------------
    // DATABASE LOCATION
    // ---------------------------------------------------------

    public string DatabasePath { get; }

    // ---------------------------------------------------------
    // DATABASE CONNECTION
    // ---------------------------------------------------------

    public SQLiteAsyncConnection Connection => _database;

    // ---------------------------------------------------------
    // CONSTRUCTOR
    // ---------------------------------------------------------

    private AppDatabase()
    {
        DatabasePath = Path.Combine(
            FileSystem.AppDataDirectory,
            "eventmanager.db3");

        _database = new SQLiteAsyncConnection(
            DatabasePath,
            SQLiteOpenFlags.ReadWrite |
            SQLiteOpenFlags.Create |
            SQLiteOpenFlags.SharedCache);
    }

    // ---------------------------------------------------------
    // INITIALIZE DATABASE
    // ---------------------------------------------------------

    public async Task InitializeAsync()
    {
        if (_isInitialized)
            return;

        await _initializationLock.WaitAsync();

        try
        {
            if (_isInitialized)
                return;

            await _database.CreateTableAsync<LocalEvent>();
            await _database.CreateTableAsync<LocalSession>();

            await MigrateEventsTableAsync();

            _isInitialized = true;

            System.Diagnostics.Debug.WriteLine(
                $"SQLite database initialized: {DatabasePath}");
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(
                $"SQLite initialization error: {ex}");

            throw;
        }
        finally
        {
            _initializationLock.Release();
        }
    }

    // ---------------------------------------------------------
    // DATABASE MIGRATIONS
    // ---------------------------------------------------------

    private async Task MigrateEventsTableAsync()
    {
        var columns = await _database.GetTableInfoAsync("Events");

        bool favoriteColumnExists = columns.Exists(
            column => string.Equals(
                column.Name,
                nameof(LocalEvent.IsFavorite),
                StringComparison.OrdinalIgnoreCase));

        if (!favoriteColumnExists)
        {
            await _database.ExecuteAsync(
                "ALTER TABLE Events ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0");

            System.Diagnostics.Debug.WriteLine(
                "SQLite migration completed: IsFavorite added.");
        }
    }

    // ---------------------------------------------------------
    // EVENTS - BASIC OPERATIONS
    // ---------------------------------------------------------

    public async Task<int> SaveEventAsync(LocalEvent eventItem)
    {
        await InitializeAsync();

        ValidateEvent(eventItem);

        return await _database.InsertOrReplaceAsync(eventItem);
    }

    public async Task SaveEventsAsync(List<LocalEvent> events)
    {
        await InitializeAsync();

        if (events == null)
            throw new ArgumentNullException(nameof(events));

        ValidateEvents(events);

        await _database.RunInTransactionAsync(transaction =>
        {
            foreach (LocalEvent eventItem in events)
                transaction.InsertOrReplace(eventItem);
        });
    }

    public async Task<LocalEvent?> GetEventByIdAsync(long eventId)
    {
        await InitializeAsync();

        return await _database.Table<LocalEvent>()
            .Where(item => item.LocalId == eventId)
            .FirstOrDefaultAsync();
    }

    public async Task<List<LocalEvent>> GetAllEventsAsync()
    {
        await InitializeAsync();

        return await _database.Table<LocalEvent>()
            .OrderBy(item => item.Date)
            .ToListAsync();
    }

    public async Task<int> DeleteEventAsync(long eventId)
    {
        await InitializeAsync();

        return await _database.DeleteAsync<LocalEvent>(eventId);
    }

    public async Task<int> ClearEventsAsync()
    {
        await InitializeAsync();

        return await _database.DeleteAllAsync<LocalEvent>();
    }

    // ---------------------------------------------------------
    // EVENTS - SAFE CLOUD RECONCILIATION
    // ---------------------------------------------------------

    public async Task ReconcileEventsAsync(
        List<LocalEvent> cloudEvents)
    {
        await InitializeAsync();

        if (cloudEvents == null)
            throw new ArgumentNullException(nameof(cloudEvents));

        ValidateEvents(cloudEvents);

        var existingEvents = await _database
            .Table<LocalEvent>()
            .ToListAsync();

        var existingById = existingEvents
            .ToDictionary(item => item.LocalId);

        var existingByDocumentId = existingEvents
            .Where(item => !string.IsNullOrWhiteSpace(
                item.FirestoreDocumentId))
            .ToDictionary(
                item => item.FirestoreDocumentId,
                StringComparer.OrdinalIgnoreCase);

        var incomingIds = new HashSet<long>();

        var incomingDocumentIds = new HashSet<string>(
            StringComparer.OrdinalIgnoreCase);

        var reconciledEvents = new List<LocalEvent>();

        foreach (LocalEvent cloudEvent in cloudEvents)
        {
            LocalEvent incoming = CopyEvent(cloudEvent);

            incoming.Deleted = false;

            existingById.TryGetValue(
                incoming.LocalId,
                out LocalEvent? existingByLocalId);

            LocalEvent? documentMatch = null;

            if (!string.IsNullOrWhiteSpace(
                incoming.FirestoreDocumentId))
            {
                existingByDocumentId.TryGetValue(
                    incoming.FirestoreDocumentId,
                    out documentMatch);
            }

            // Same local ID must not identify another cloud event.
            if (existingByLocalId != null
                && !string.IsNullOrWhiteSpace(
                    existingByLocalId.FirestoreDocumentId)
                && !string.IsNullOrWhiteSpace(
                    incoming.FirestoreDocumentId)
                && !string.Equals(
                    existingByLocalId.FirestoreDocumentId,
                    incoming.FirestoreDocumentId,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Event identity conflict for local ID " +
                    $"{incoming.LocalId}.");
            }

            // Same Firestore document must not have another local ID.
            if (documentMatch != null
                && documentMatch.LocalId != incoming.LocalId)
            {
                throw new InvalidOperationException(
                    $"Event identity conflict for Firestore document " +
                    $"{incoming.FirestoreDocumentId}.");
            }

            LocalEvent? existing =
                existingByLocalId ?? documentMatch;

            // Preserve locally stored favourite.
            if (existing != null)
                incoming.IsFavorite = existing.IsFavorite;

            incoming.LastSyncedUtc = DateTime.UtcNow;

            reconciledEvents.Add(incoming);
            incomingIds.Add(incoming.LocalId);

            if (!string.IsNullOrWhiteSpace(
                incoming.FirestoreDocumentId))
            {
                incomingDocumentIds.Add(
                    incoming.FirestoreDocumentId);
            }
        }

        // Identify events absent from the cloud snapshot.
        var staleEventIds = existingEvents
            .Where(existing =>
                !incomingIds.Contains(existing.LocalId)
                && (string.IsNullOrWhiteSpace(
                    existing.FirestoreDocumentId)
                || !incomingDocumentIds.Contains(
                    existing.FirestoreDocumentId)))
            .Select(existing => existing.LocalId)
            .ToList();

        await _database.RunInTransactionAsync(transaction =>
        {
            foreach (long staleEventId in staleEventIds)
            {
                transaction.Execute(
                    "DELETE FROM Sessions WHERE EventId = ?",
                    staleEventId);
            }

            foreach (long staleEventId in staleEventIds)
            {
                transaction.Delete<LocalEvent>(staleEventId);
            }

            foreach (LocalEvent eventItem in reconciledEvents)
            {
                transaction.InsertOrReplace(eventItem);
            }
        });

        System.Diagnostics.Debug.WriteLine(
            $"Event reconciliation completed. " +
            $"Cloud events: {reconciledEvents.Count}, " +
            $"Removed local events: {staleEventIds.Count}");
    }

    // ---------------------------------------------------------
    // SESSIONS - BASIC OPERATIONS
    // ---------------------------------------------------------

    public async Task<int> SaveSessionAsync(LocalSession session)
    {
        await InitializeAsync();

        ValidateSession(session);

        return await _database.InsertOrReplaceAsync(session);
    }

    public async Task SaveSessionsAsync(List<LocalSession> sessions)
    {
        await InitializeAsync();

        if (sessions == null)
            throw new ArgumentNullException(nameof(sessions));

        ValidateSessions(sessions);

        await _database.RunInTransactionAsync(transaction =>
        {
            foreach (LocalSession session in sessions)
                transaction.InsertOrReplace(session);
        });
    }

    // ---------------------------------------------------------
    // REPLACE CACHED SESSIONS FOR ONE EVENT
    // ---------------------------------------------------------

    public async Task ReplaceSessionsForEventAsync(
        long eventId,
        List<LocalSession> sessions)
    {
        await ReconcileSessionsForEventAsync(eventId, sessions);
    }

    // ---------------------------------------------------------
    // SESSIONS - SAFE CLOUD RECONCILIATION
    // ---------------------------------------------------------

    public async Task ReconcileSessionsForEventAsync(
        long eventId,
        List<LocalSession> cloudSessions)
    {
        await InitializeAsync();

        if (eventId <= 0)
            throw new ArgumentOutOfRangeException(
                nameof(eventId),
                "A valid event ID is required.");

        if (cloudSessions == null)
            throw new ArgumentNullException(nameof(cloudSessions));

        ValidateSessions(cloudSessions);

        if (cloudSessions.Any(session =>
            session.EventId != eventId))
        {
            throw new InvalidOperationException(
                "Cloud sessions contain records belonging " +
                "to another event.");
        }

        var existingSessions = await _database
            .Table<LocalSession>()
            .Where(session => session.EventId == eventId)
            .ToListAsync();

        var existingById = existingSessions
            .ToDictionary(session => session.LocalId);

        var existingByDocumentId = existingSessions
            .Where(session => !string.IsNullOrWhiteSpace(
                session.FirestoreDocumentId))
            .ToDictionary(
                session => session.FirestoreDocumentId,
                StringComparer.OrdinalIgnoreCase);

        var reconciledSessions = new List<LocalSession>();

        foreach (LocalSession cloudSession in cloudSessions)
        {
            LocalSession incoming = CopySession(cloudSession);

            existingById.TryGetValue(
                incoming.LocalId,
                out LocalSession? existingByLocalId);

            LocalSession? documentMatch = null;

            if (!string.IsNullOrWhiteSpace(
                incoming.FirestoreDocumentId))
            {
                existingByDocumentId.TryGetValue(
                    incoming.FirestoreDocumentId,
                    out documentMatch);
            }

            // Same local ID must not identify another session.
            if (existingByLocalId != null
                && !string.IsNullOrWhiteSpace(
                    existingByLocalId.FirestoreDocumentId)
                && !string.IsNullOrWhiteSpace(
                    incoming.FirestoreDocumentId)
                && !string.Equals(
                    existingByLocalId.FirestoreDocumentId,
                    incoming.FirestoreDocumentId,
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    $"Session identity conflict for local ID " +
                    $"{incoming.LocalId}.");
            }

            // Same Firestore document must not have another local ID.
            if (documentMatch != null
                && documentMatch.LocalId != incoming.LocalId)
            {
                throw new InvalidOperationException(
                    $"Session identity conflict for Firestore document " +
                    $"{incoming.FirestoreDocumentId}.");
            }

            incoming.Deleted = false;
            incoming.LastSyncedUtc = DateTime.UtcNow;

            reconciledSessions.Add(incoming);
        }

        await _database.RunInTransactionAsync(transaction =>
        {
            transaction.Execute(
                "DELETE FROM Sessions WHERE EventId = ?",
                eventId);

            foreach (LocalSession session in reconciledSessions)
            {
                transaction.InsertOrReplace(session);
            }
        });

        System.Diagnostics.Debug.WriteLine(
            $"Session reconciliation completed for Event ID " +
            $"{eventId}. Sessions: {reconciledSessions.Count}");
    }

    // ---------------------------------------------------------
    // SESSIONS - READ OPERATIONS
    // ---------------------------------------------------------

    public async Task<LocalSession?> GetSessionByIdAsync(long sessionId)
    {
        await InitializeAsync();

        return await _database.Table<LocalSession>()
            .Where(item => item.LocalId == sessionId)
            .FirstOrDefaultAsync();
    }

    public async Task<List<LocalSession>> GetSessionsForEventAsync(
        long eventId)
    {
        await InitializeAsync();

        return await _database.Table<LocalSession>()
            .Where(item => item.EventId == eventId)
            .OrderBy(item => item.Time)
            .ToListAsync();
    }

    public async Task<List<LocalSession>> GetAllSessionsAsync()
    {
        await InitializeAsync();

        return await _database.Table<LocalSession>()
            .OrderBy(item => item.Time)
            .ToListAsync();
    }

    public async Task<int> DeleteSessionAsync(long sessionId)
    {
        await InitializeAsync();

        return await _database.DeleteAsync<LocalSession>(sessionId);
    }

    public async Task<int> ClearSessionsAsync()
    {
        await InitializeAsync();

        return await _database.DeleteAllAsync<LocalSession>();
    }

    // ---------------------------------------------------------
    // CLEAR ALL LOCAL DATA
    // ---------------------------------------------------------

    public async Task ClearAllAsync()
    {
        await InitializeAsync();

        await _database.RunInTransactionAsync(transaction =>
        {
            transaction.DeleteAll<LocalSession>();
            transaction.DeleteAll<LocalEvent>();
        });
    }

    // ---------------------------------------------------------
    // VALIDATION
    // ---------------------------------------------------------

    private static void ValidateEvent(LocalEvent eventItem)
    {
        if (eventItem == null)
            throw new ArgumentNullException(nameof(eventItem));

        if (eventItem.LocalId <= 0)
            throw new InvalidOperationException(
                "Event local ID must be greater than zero.");
    }

    private static void ValidateEvents(List<LocalEvent> events)
    {
        foreach (LocalEvent eventItem in events)
            ValidateEvent(eventItem);

        if (events.GroupBy(item => item.LocalId)
            .Any(group => group.Count() > 1))
        {
            throw new InvalidOperationException(
                "Duplicate event local IDs detected.");
        }

        var documentIds = events
            .Where(item => !string.IsNullOrWhiteSpace(
                item.FirestoreDocumentId))
            .Select(item => item.FirestoreDocumentId)
            .ToList();

        if (documentIds.Distinct(
            StringComparer.OrdinalIgnoreCase).Count()
            != documentIds.Count)
        {
            throw new InvalidOperationException(
                "Duplicate event Firestore document IDs detected.");
        }
    }

    private static void ValidateSession(LocalSession session)
    {
        if (session == null)
            throw new ArgumentNullException(nameof(session));

        if (session.LocalId <= 0)
            throw new InvalidOperationException(
                "Session local ID must be greater than zero.");

        if (session.EventId <= 0)
            throw new InvalidOperationException(
                "Session event ID must be greater than zero.");
    }

    private static void ValidateSessions(List<LocalSession> sessions)
    {
        foreach (LocalSession session in sessions)
            ValidateSession(session);

        if (sessions.GroupBy(item => item.LocalId)
            .Any(group => group.Count() > 1))
        {
            throw new InvalidOperationException(
                "Duplicate session local IDs detected.");
        }

        var documentIds = sessions
            .Where(item => !string.IsNullOrWhiteSpace(
                item.FirestoreDocumentId))
            .Select(item => item.FirestoreDocumentId)
            .ToList();

        if (documentIds.Distinct(
            StringComparer.OrdinalIgnoreCase).Count()
            != documentIds.Count)
        {
            throw new InvalidOperationException(
                "Duplicate session Firestore document IDs detected.");
        }
    }

    // ---------------------------------------------------------
    // COPY HELPERS
    // ---------------------------------------------------------

    private static LocalEvent CopyEvent(LocalEvent source)
    {
        return new LocalEvent
        {
            LocalId = source.LocalId,
            FirestoreDocumentId =
                source.FirestoreDocumentId ?? string.Empty,
            Name = source.Name ?? string.Empty,
            Date = source.Date ?? string.Empty,
            Location = source.Location ?? string.Empty,
            Organiser = source.Organiser ?? string.Empty,
            Description = source.Description ?? string.Empty,
            ContactEmail = source.ContactEmail ?? string.Empty,
            ContactPhone = source.ContactPhone ?? string.Empty,
            Status = source.Status ?? string.Empty,
            Type = source.Type ?? string.Empty,
            RecordType = source.RecordType ?? "event",
            Deleted = source.Deleted,
            IsFavorite = source.IsFavorite,
            LastSyncedUtc = source.LastSyncedUtc
        };
    }

    private static LocalSession CopySession(LocalSession source)
    {
        return new LocalSession
        {
            LocalId = source.LocalId,
            FirestoreDocumentId =
                source.FirestoreDocumentId ?? string.Empty,
            EventId = source.EventId,
            EventDocumentId = source.EventDocumentId ?? string.Empty,
            Name = source.Name ?? string.Empty,
            Time = source.Time ?? string.Empty,
            Speaker = source.Speaker ?? string.Empty,
            Room = source.Room ?? string.Empty,
            Type = source.Type ?? string.Empty,
            Description = source.Description ?? string.Empty,
            Latitude = source.Latitude,
            Longitude = source.Longitude,
            GpsAddress = source.GpsAddress ?? string.Empty,
            RecordType = source.RecordType ?? "session",
            Deleted = source.Deleted,
            LastSyncedUtc = source.LastSyncedUtc
        };
    }
}
