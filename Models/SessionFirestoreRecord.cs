using Plugin.Firebase.Firestore;

namespace EventManagerHybridApp.Models;

public class SessionFirestoreRecord : IFirestoreObject
{
    // ---------------------------------------------------------
    // FIRESTORE DOCUMENT ID
    // ---------------------------------------------------------

    [FirestoreDocumentId]
    public string DocumentId { get; set; } = string.Empty;

    // ---------------------------------------------------------
    // SESSION IDENTIFICATION
    // ---------------------------------------------------------

    [FirestoreProperty("localId")]
    public long LocalId { get; set; }

    [FirestoreProperty("name")]
    public string Name { get; set; } = string.Empty;

    // ---------------------------------------------------------
    // SESSION INFORMATION
    // ---------------------------------------------------------

    [FirestoreProperty("time")]
    public string Time { get; set; } = string.Empty;

    [FirestoreProperty("speaker")]
    public string Speaker { get; set; } = string.Empty;

    [FirestoreProperty("room")]
    public string Room { get; set; } = string.Empty;

    [FirestoreProperty("type")]
    public string Type { get; set; } = string.Empty;

    [FirestoreProperty("description")]
    public string Description { get; set; } = string.Empty;

    // ---------------------------------------------------------
    // EVENT RELATIONSHIP
    // ---------------------------------------------------------

    [FirestoreProperty("eventId")]
    public long EventId { get; set; }

    [FirestoreProperty("eventDocumentId")]
    public string? EventDocumentId { get; set; }

    // ---------------------------------------------------------
    // RECORD MANAGEMENT
    // ---------------------------------------------------------

    [FirestoreProperty("recordType")]
    public string RecordType { get; set; } = string.Empty;

    [FirestoreProperty("deleted")]
    public bool Deleted { get; set; }

    // ---------------------------------------------------------
    // GPS INFORMATION
    // ---------------------------------------------------------

    [FirestoreProperty("latitude")]
    public double? Latitude { get; set; }

    [FirestoreProperty("longitude")]
    public double? Longitude { get; set; }

    [FirestoreProperty("gpsAddress")]
    public string GpsAddress { get; set; } = string.Empty;
}
