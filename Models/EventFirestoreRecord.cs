using Plugin.Firebase.Firestore;

namespace EventManagerHybridApp.Models;

public sealed class EventFirestoreRecord : IFirestoreObject
{
    [FirestoreDocumentId]
    public string DocumentId { get; set; } = string.Empty;

    [FirestoreProperty("localId")]
    public int LocalId { get; set; }

    [FirestoreProperty("name")]
    public string Name { get; set; } = string.Empty;

    [FirestoreProperty("date")]
    public string Date { get; set; } = string.Empty;

    [FirestoreProperty("location")]
    public string Location { get; set; } = string.Empty;

    [FirestoreProperty("organiser")]
    public string Organiser { get; set; } = string.Empty;

    [FirestoreProperty("description")]
    public string Description { get; set; } = string.Empty;

    [FirestoreProperty("contactEmail")]
    public string ContactEmail { get; set; } = string.Empty;

    [FirestoreProperty("contactPhone")]
    public string ContactPhone { get; set; } = string.Empty;

    [FirestoreProperty("status")]
    public string Status { get; set; } = string.Empty;

    [FirestoreProperty("type")]
    public string Type { get; set; } = string.Empty;

    [FirestoreProperty("recordType")]
    public string RecordType { get; set; } = string.Empty;

    [FirestoreProperty("deleted")]
    public bool Deleted { get; set; }
}
