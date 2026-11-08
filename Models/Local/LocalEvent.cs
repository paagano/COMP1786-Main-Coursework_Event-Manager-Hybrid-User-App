using SQLite;

namespace EventManagerHybridApp.Models.Local;

[Table("Events")]
public class LocalEvent
{
    // ---------------------------------------------------------
    // PRIMARY KEY
    // ---------------------------------------------------------

    [PrimaryKey]
    public long LocalId { get; set; }

    // ---------------------------------------------------------
    // FIRESTORE IDENTIFICATION
    // ---------------------------------------------------------

    [Indexed]
    public string FirestoreDocumentId { get; set; } = string.Empty;

    // ---------------------------------------------------------
    // EVENT DETAILS
    // ---------------------------------------------------------

    public string Name { get; set; } = string.Empty;

    public string Date { get; set; } = string.Empty;

    public string Location { get; set; } = string.Empty;

    public string Organiser { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public string ContactEmail { get; set; } = string.Empty;

    public string ContactPhone { get; set; } = string.Empty;

    public string Status { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;

    // ---------------------------------------------------------
    // RECORD MANAGEMENT
    // ---------------------------------------------------------

    public string RecordType { get; set; } = "event";

    public bool Deleted { get; set; }

    // ---------------------------------------------------------
    // OFFLINE FAVOURITES
    // ---------------------------------------------------------

    // Local-only favourite flag.
    // Persisted in SQLite and independent of Firestore.
    public bool IsFavorite { get; set; }

    // ---------------------------------------------------------
    // SYNCHRONIZATION
    // ---------------------------------------------------------

    public DateTime LastSyncedUtc { get; set; }
}
