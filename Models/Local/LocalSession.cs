using SQLite;

namespace EventManagerHybridApp.Models.Local;

[Table("Sessions")]
public class LocalSession
{
    [PrimaryKey]
    public long LocalId { get; set; }

    [Indexed]
    public string FirestoreDocumentId { get; set; } = string.Empty;

    [Indexed]
    public long EventId { get; set; }

    public string EventDocumentId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string Time { get; set; } = string.Empty;

    public string Speaker { get; set; } = string.Empty;

    public string Room { get; set; } = string.Empty;

    public string Type { get; set; } = string.Empty;

    public string Description { get; set; } = string.Empty;

    public double Latitude { get; set; }

    public double Longitude { get; set; }

    public string GpsAddress { get; set; } = string.Empty;

    public string RecordType { get; set; } = "session";

    public bool Deleted { get; set; }

    public DateTime LastSyncedUtc { get; set; }
}
