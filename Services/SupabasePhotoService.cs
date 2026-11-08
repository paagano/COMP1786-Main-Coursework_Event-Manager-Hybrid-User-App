using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using System.Diagnostics;

#if ANDROID
using Android.Gms.Tasks;
#endif

namespace EventManagerHybridApp.Services;

public sealed class SupabasePhotoService
{
    private const string FunctionUrl =
        "https://jyewhswjupzfpspscztw.supabase.co/functions/v1/event-manager-photos";

    private static readonly HttpClient HttpClient = new()
    {
        Timeout = TimeSpan.FromSeconds(60)
    };

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private const string DiagnosticTag = "SUPABASE_PHOTOS";

    // ---------------------------------------------------------
    // PHOTO MODEL
    // ---------------------------------------------------------

    public sealed class PhotoItem
    {
        public string Name { get; set; } = string.Empty;
        public string StoragePath { get; set; } = string.Empty;
        public string SignedUrl { get; set; } = string.Empty;
        public string CreatedAt { get; set; } = string.Empty;
        public string UpdatedAt { get; set; } = string.Empty;
        public Dictionary<string, object>? Metadata { get; set; }
    }

    // ---------------------------------------------------------
    // RESPONSE MODELS
    // ---------------------------------------------------------

    private sealed class PhotoListResponse
    {
        public bool Success { get; set; }
        public List<PhotoItem>? Photos { get; set; }
        public int Count { get; set; }
        public string? Error { get; set; }
    }

    private sealed class SignedUrlResponse
    {
        public bool Success { get; set; }
        public string? SignedUrl { get; set; }
        public int ExpiresInSeconds { get; set; }
        public string? Error { get; set; }
    }

    private sealed class UploadResponse
    {
        public bool Success { get; set; }
        public string? StoragePath { get; set; }
        public string? OwnerUid { get; set; }
        public string? Error { get; set; }
    }

    private sealed class DeleteResponse
    {
        public bool Success { get; set; }
        public bool Deleted { get; set; }
        public string? Error { get; set; }
    }

    // ---------------------------------------------------------
    // FIREBASE ANONYMOUS AUTHENTICATION TOKEN
    // ---------------------------------------------------------

    private static async Task<string> GetFirebaseIdTokenAsync()
    {
#if ANDROID
        var firebaseUser =
            Firebase.Auth.FirebaseAuth.Instance.CurrentUser;

        if (firebaseUser == null)
        {
            throw new InvalidOperationException(
                "No authenticated Firebase user is available. " +
                "Please sign in anonymously first.");
        }

        Debug.WriteLine(
            $"[{DiagnosticTag}] Firebase UID: {firebaseUser.Uid}");

        var completion =
            new TaskCompletionSource<string>();

        firebaseUser.GetIdToken(false)
            .AddOnCompleteListener(
                new FirebaseTokenListener(completion));

        return await completion.Task;
#else
        throw new PlatformNotSupportedException(
            "Firebase photo authentication is supported on Android.");
#endif
    }

#if ANDROID
    private sealed class FirebaseTokenListener :
        Java.Lang.Object,
        Android.Gms.Tasks.IOnCompleteListener
    {
        private readonly TaskCompletionSource<string> _completion;

        public FirebaseTokenListener(
            TaskCompletionSource<string> completion)
        {
            _completion = completion;
        }

        public void OnComplete(Android.Gms.Tasks.Task task)
        {
            if (!task.IsSuccessful)
            {
                _completion.TrySetException(
                    task.Exception ??
                    new System.Exception(
                        "Unable to retrieve Firebase ID token."));
                return;
            }

            try
            {
                var tokenResult =
                    task.Result as Firebase.Auth.GetTokenResult;

                string token =
                    tokenResult?.Token ?? string.Empty;

                if (string.IsNullOrWhiteSpace(token))
                {
                    _completion.TrySetException(
                        new System.Exception(
                            "Firebase returned an empty ID token."));
                    return;
                }

                _completion.TrySetResult(token);
            }
            catch (System.Exception ex)
            {
                _completion.TrySetException(ex);
            }
        }
    }
#endif

    // ---------------------------------------------------------
    // LIST EVENT OR SESSION PHOTOS
    // ---------------------------------------------------------

    public async Task<List<PhotoItem>> GetPhotosAsync(
        string entityType,
        string entityId)
    {
        ValidateEntity(entityType, entityId);

        Debug.WriteLine(
            $"[{DiagnosticTag}] ========================================");

        Debug.WriteLine(
            $"[{DiagnosticTag}] GetPhotosAsync START");

        Debug.WriteLine(
            $"[{DiagnosticTag}] EntityType: {entityType}");

        Debug.WriteLine(
            $"[{DiagnosticTag}] EntityId: {entityId}");

        string token = await GetFirebaseIdTokenAsync();

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            FunctionUrl);

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        request.Headers.Add("x-action", "list");
        request.Headers.Add("x-entity-type", entityType);
        request.Headers.Add("x-entity-id", entityId);

        request.Content = new StringContent(
            "{}",
            Encoding.UTF8,
            "application/json");

        Debug.WriteLine(
            $"[{DiagnosticTag}] Sending list request to Edge Function");

        using HttpResponseMessage response =
            await HttpClient.SendAsync(request);

        string responseText =
            await response.Content.ReadAsStringAsync();

        // -----------------------------------------------------
        // DIAGNOSTIC 1: RAW EDGE FUNCTION RESPONSE
        // -----------------------------------------------------

        Debug.WriteLine(
            $"[{DiagnosticTag}] LIST HTTP STATUS: " +
            $"{(int)response.StatusCode}");

        Debug.WriteLine(
            $"[{DiagnosticTag}] SUPABASE PHOTO LIST RESPONSE: " +
            responseText);

        if (!response.IsSuccessStatusCode)
        {
            Debug.WriteLine(
                $"[{DiagnosticTag}] LIST REQUEST FAILED");

            throw new InvalidOperationException(
                $"Photo listing failed " +
                $"({(int)response.StatusCode}): " +
                GetErrorMessage(responseText));
        }

        PhotoListResponse? result =
            JsonSerializer.Deserialize<PhotoListResponse>(
                responseText,
                JsonOptions);

        if (result == null)
        {
            Debug.WriteLine(
                $"[{DiagnosticTag}] DESERIALIZATION RESULT IS NULL");

            throw new InvalidOperationException(
                "Unable to deserialize Supabase photo listing.");
        }

        Debug.WriteLine(
            $"[{DiagnosticTag}] Response Success: {result.Success}");

        Debug.WriteLine(
            $"[{DiagnosticTag}] Response Count: {result.Count}");

        if (!result.Success)
        {
            Debug.WriteLine(
                $"[{DiagnosticTag}] Edge Function Error: {result.Error}");

            throw new InvalidOperationException(
                result.Error ??
                "Unable to retrieve photos.");
        }

        List<PhotoItem> photos =
            result.Photos ?? new List<PhotoItem>();

        // -----------------------------------------------------
        // DIAGNOSTIC 2: DESERIALIZED PHOTO COUNT
        // -----------------------------------------------------

        Debug.WriteLine(
            $"[{DiagnosticTag}] SUPABASE PHOTO COUNT: {photos.Count}");

        Debug.WriteLine(
            $"[{DiagnosticTag}] Deserialized photo count: " +
            $"{photos.Count}");

        // -----------------------------------------------------
        // DIAGNOSTIC 3: STORAGE PATHS + SIGNED URL GENERATION
        // -----------------------------------------------------

        foreach (PhotoItem photo in photos)
        {
            Debug.WriteLine(
                $"[{DiagnosticTag}] SUPABASE PHOTO NAME: " +
                $"{photo.Name}");

            Debug.WriteLine(
                $"[{DiagnosticTag}] SUPABASE PHOTO STORAGE PATH: " +
                $"{photo.StoragePath}");

            if (string.IsNullOrWhiteSpace(photo.StoragePath))
            {
                Debug.WriteLine(
                    $"[{DiagnosticTag}] WARNING: Empty storage path. " +
                    "Skipping photo.");

                continue;
            }

            try
            {
                Debug.WriteLine(
                    $"[{DiagnosticTag}] Requesting signed URL...");

                photo.SignedUrl =
                    await GetPhotoUrlAsync(photo.StoragePath);

                Debug.WriteLine(
                    $"[{DiagnosticTag}] Signed URL generated: " +
                    $"{!string.IsNullOrWhiteSpace(photo.SignedUrl)}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[{DiagnosticTag}] SIGNED URL ERROR: " +
                    $"{ex.Message}");

                throw;
            }
        }

        Debug.WriteLine(
            $"[{DiagnosticTag}] GetPhotosAsync COMPLETE");

        Debug.WriteLine(
            $"[{DiagnosticTag}] Final photo count: {photos.Count}");

        Debug.WriteLine(
            $"[{DiagnosticTag}] ========================================");

        return photos;
    }

    // ---------------------------------------------------------
    // GET SIGNED URL
    // ---------------------------------------------------------

    public async Task<string> GetPhotoUrlAsync(
        string storagePath)
    {
        if (string.IsNullOrWhiteSpace(storagePath))
        {
            throw new ArgumentException(
                "Storage path is required.",
                nameof(storagePath));
        }

        Debug.WriteLine(
            $"[{DiagnosticTag}] GetPhotoUrlAsync START");

        Debug.WriteLine(
            $"[{DiagnosticTag}] Requested storage path: " +
            storagePath);

        string token = await GetFirebaseIdTokenAsync();

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            FunctionUrl);

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        request.Headers.Add("x-action", "get-url");
        request.Headers.Add("x-storage-path", storagePath);

        request.Content = new StringContent(
            "{}",
            Encoding.UTF8,
            "application/json");

        using HttpResponseMessage response =
            await HttpClient.SendAsync(request);

        string responseText =
            await response.Content.ReadAsStringAsync();

        Debug.WriteLine(
            $"[{DiagnosticTag}] GET-URL HTTP STATUS: " +
            $"{(int)response.StatusCode}");

        Debug.WriteLine(
            $"[{DiagnosticTag}] GET-URL RESPONSE: " +
            responseText);

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Unable to obtain photo URL " +
                $"({(int)response.StatusCode}): " +
                GetErrorMessage(responseText));
        }

        SignedUrlResponse? result =
            JsonSerializer.Deserialize<SignedUrlResponse>(
                responseText,
                JsonOptions);

        if (result == null ||
            !result.Success ||
            string.IsNullOrWhiteSpace(result.SignedUrl))
        {
            throw new InvalidOperationException(
                result?.Error ??
                "Supabase did not return a signed URL.");
        }

        Debug.WriteLine(
            $"[{DiagnosticTag}] Signed URL successfully returned.");

        return result.SignedUrl;
    }

    // ---------------------------------------------------------
    // UPLOAD PHOTO
    // ---------------------------------------------------------

    public async Task<string> UploadPhotoAsync(
        string entityType,
        string entityId,
        string localFilePath,
        string? ownerUid = null)
    {
        ValidateEntity(entityType, entityId);

        if (string.IsNullOrWhiteSpace(localFilePath) ||
            !File.Exists(localFilePath))
        {
            throw new FileNotFoundException(
                "The selected photo file was not found.",
                localFilePath);
        }

        var fileInfo = new FileInfo(localFilePath);

        if (fileInfo.Length == 0 ||
            fileInfo.Length > 5 * 1024 * 1024)
        {
            throw new InvalidOperationException(
                "Photo must be between 1 byte and 5 MB.");
        }

        string token = await GetFirebaseIdTokenAsync();
        string contentType = GetMimeType(localFilePath);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            FunctionUrl);

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        request.Headers.Add("x-action", "upload");
        request.Headers.Add("x-entity-type", entityType);
        request.Headers.Add("x-entity-id", entityId);

        if (!string.IsNullOrWhiteSpace(ownerUid))
        {
            request.Headers.Add("x-owner-uid", ownerUid);
        }

        var fileContent = new ByteArrayContent(
            await File.ReadAllBytesAsync(localFilePath));

        fileContent.Headers.ContentType =
            new MediaTypeHeaderValue(contentType);

        request.Content = fileContent;

        using HttpResponseMessage response =
            await HttpClient.SendAsync(request);

        string responseText =
            await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Photo upload failed " +
                $"({(int)response.StatusCode}): " +
                GetErrorMessage(responseText));
        }

        UploadResponse? result =
            JsonSerializer.Deserialize<UploadResponse>(
                responseText,
                JsonOptions);

        if (result == null ||
            !result.Success ||
            string.IsNullOrWhiteSpace(result.StoragePath))
        {
            throw new InvalidOperationException(
                result?.Error ??
                "Photo upload was not confirmed.");
        }

        return result.StoragePath;
    }

    // ---------------------------------------------------------
    // DELETE PHOTO
    // ---------------------------------------------------------

    public async Task<bool> DeletePhotoAsync(
        string storagePath)
    {
        if (string.IsNullOrWhiteSpace(storagePath))
        {
            throw new ArgumentException(
                "Storage path is required.",
                nameof(storagePath));
        }

        string token = await GetFirebaseIdTokenAsync();

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            FunctionUrl);

        request.Headers.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

        request.Headers.Add("x-action", "delete");
        request.Headers.Add("x-storage-path", storagePath);

        request.Content = new StringContent(
            "{}",
            Encoding.UTF8,
            "application/json");

        using HttpResponseMessage response =
            await HttpClient.SendAsync(request);

        string responseText =
            await response.Content.ReadAsStringAsync();

        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(
                $"Photo deletion failed " +
                $"({(int)response.StatusCode}): " +
                GetErrorMessage(responseText));
        }

        DeleteResponse? result =
            JsonSerializer.Deserialize<DeleteResponse>(
                responseText,
                JsonOptions);

        return result?.Success == true &&
               result.Deleted;
    }

    // ---------------------------------------------------------
    // VALIDATION
    // ---------------------------------------------------------

    private static void ValidateEntity(
        string entityType,
        string entityId)
    {
        if (entityType != "event" &&
            entityType != "session")
        {
            throw new ArgumentException(
                "Entity type must be 'event' or 'session'.");
        }

        if (string.IsNullOrWhiteSpace(entityId))
        {
            throw new ArgumentException(
                "Event/session ID is required.");
        }

        if (entityId.Length > 100 ||
            !System.Text.RegularExpressions.Regex.IsMatch(
                entityId,
                "^[a-zA-Z0-9_-]{1,100}$"))
        {
            throw new ArgumentException(
                "Invalid event/session ID.");
        }
    }

    // ---------------------------------------------------------
    // MIME TYPE
    // ---------------------------------------------------------

    private static string GetMimeType(string filePath)
    {
        string extension =
            Path.GetExtension(filePath).ToLowerInvariant();

        return extension switch
        {
            ".jpg" or ".jpeg" => "image/jpeg",
            ".png" => "image/png",
            ".webp" => "image/webp",

            _ => throw new InvalidOperationException(
                "Only JPEG, PNG and WebP photos are supported.")
        };
    }

    // ---------------------------------------------------------
    // ERROR MESSAGE
    // ---------------------------------------------------------

    private static string GetErrorMessage(string responseText)
    {
        try
        {
            using JsonDocument document =
                JsonDocument.Parse(responseText);

            if (document.RootElement.TryGetProperty(
                    "error",
                    out JsonElement error))
            {
                return error.GetString() ??
                       responseText;
            }
        }
        catch
        {
            // Response was not JSON.
        }

        return string.IsNullOrWhiteSpace(responseText)
            ? "No response details were returned."
            : responseText;
    }
}
