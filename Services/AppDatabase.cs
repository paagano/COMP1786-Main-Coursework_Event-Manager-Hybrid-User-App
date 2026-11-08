using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;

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

            // Create Events table.
            await _database.CreateTableAsync<LocalEvent>();

            // Create Sessions table.
            await _database.CreateTableAsync<LocalSession>();

            // Upgrade existing Events tables.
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
        // Retrieve existing Events table columns.
        var columns = await _database.GetTableInfoAsync("Events");

        bool favoriteColumnExists = columns.Exists(
            column => string.Equals(
                column.Name,
                nameof(LocalEvent.IsFavorite),
                StringComparison.OrdinalIgnoreCase));

        // Add IsFavorite to existing installations.
        if (!favoriteColumnExists)
        {
            await _database.ExecuteAsync(
                "ALTER TABLE Events ADD COLUMN IsFavorite INTEGER NOT NULL DEFAULT 0");

            System.Diagnostics.Debug.WriteLine(
                "SQLite migration completed: IsFavorite added.");
        }
    }

    // ---------------------------------------------------------
    // EVENTS TABLE
    // ---------------------------------------------------------

    public async Task<int> SaveEventAsync(LocalEvent eventItem)
    {
        await InitializeAsync();

        return await _database.InsertOrReplaceAsync(eventItem);
    }

    public async Task SaveEventsAsync(List<LocalEvent> events)
    {
        await InitializeAsync();

        await _database.RunInTransactionAsync(transaction =>
        {
            foreach (LocalEvent eventItem in events)
            {
                transaction.InsertOrReplace(eventItem);
            }
        });
    }

    public async Task<LocalEvent?> GetEventByIdAsync(long eventId)
    {
        await InitializeAsync();

        return await _database
            .Table<LocalEvent>()
            .Where(item => item.LocalId == eventId)
            .FirstOrDefaultAsync();
    }

    public async Task<List<LocalEvent>> GetAllEventsAsync()
    {
        await InitializeAsync();

        return await _database
            .Table<LocalEvent>()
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
    // SESSIONS TABLE
    // ---------------------------------------------------------

    public async Task<int> SaveSessionAsync(LocalSession session)
    {
        await InitializeAsync();

        return await _database.InsertOrReplaceAsync(session);
    }

    public async Task SaveSessionsAsync(List<LocalSession> sessions)
    {
        await InitializeAsync();

        await _database.RunInTransactionAsync(transaction =>
        {
            foreach (LocalSession session in sessions)
            {
                transaction.InsertOrReplace(session);
            }
        });
    }


    // ---------------------------------------------------------
    // REPLACE CACHED SESSIONS FOR ONE EVENT
    // ---------------------------------------------------------

    public async Task ReplaceSessionsForEventAsync(
        long eventId,
        List<LocalSession> sessions)
    {
        await InitializeAsync();

        await _database.RunInTransactionAsync(transaction =>
        {
            // Delete only sessions belonging to this event.
            transaction.Execute(
                "DELETE FROM Sessions WHERE EventId = ?",
                eventId);

            // Insert the successfully retrieved cloud snapshot.
            foreach (LocalSession session in sessions)
            {
                transaction.InsertOrReplace(session);
            }
        });
    }


    public async Task<LocalSession?> GetSessionByIdAsync(long sessionId)
    {
        await InitializeAsync();

        return await _database
            .Table<LocalSession>()
            .Where(item => item.LocalId == sessionId)
            .FirstOrDefaultAsync();
    }

    public async Task<List<LocalSession>> GetSessionsForEventAsync(long eventId)
    {
        await InitializeAsync();

        return await _database
            .Table<LocalSession>()
            .Where(item => item.EventId == eventId)
            .OrderBy(item => item.Time)
            .ToListAsync();
    }

    public async Task<List<LocalSession>> GetAllSessionsAsync()
    {
        await InitializeAsync();

        return await _database
            .Table<LocalSession>()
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
}
