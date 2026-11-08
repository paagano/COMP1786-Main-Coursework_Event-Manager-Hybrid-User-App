using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Storage;
using Microsoft.Maui.ApplicationModel;
using EventManagerHybridApp.Services;

namespace EventManagerHybridApp.Views;

public partial class EventGalleryPage : ContentPage, IQueryAttributable
{
    private readonly SupabasePhotoService _photoService;
    private readonly OfflineModeService _offlineModeService;

    private static readonly HttpClient HttpClient = new();

    private string _eventId = string.Empty;
    private string _eventName = "Event Photos";

    private bool _isLoading;
    private bool _isPageActive;
    private bool _reloadRequested;

    public ObservableCollection<GalleryPhoto> Photos { get; } = new();

    private string EventCacheDirectory =>
        Path.Combine(
            FileSystem.AppDataDirectory,
            "PhotoCache",
            "Events",
            SanitizeFileName(_eventId));

    private string EventManifestPath =>
        Path.Combine(EventCacheDirectory, "manifest.json");

    public EventGalleryPage(
        SupabasePhotoService photoService,
        OfflineModeService offlineModeService)
    {
        InitializeComponent();

        _photoService = photoService
            ?? throw new ArgumentNullException(nameof(photoService));

        _offlineModeService = offlineModeService
            ?? throw new ArgumentNullException(nameof(offlineModeService));

        PhotosCollectionView.BindingContext = this;
    }

    // ---------------------------------------------------------
    // RECEIVE EVENT DATA FROM SHELL NAVIGATION
    // ---------------------------------------------------------

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("EventId", out object? eventId))
            _eventId = eventId?.ToString() ?? string.Empty;

        if (query.TryGetValue("EventName", out object? eventName))
            _eventName = eventName?.ToString() ?? "Event Photos";

        GalleryTitleLabel.Text = _eventName;

        if (!string.IsNullOrWhiteSpace(_eventId))
            _ = LoadPhotosAsync();
    }

    // ---------------------------------------------------------
    // PAGE APPEARING
    // ---------------------------------------------------------

    protected override void OnAppearing()
    {
        base.OnAppearing();

        _isPageActive = true;

        _offlineModeService.ModeChanged -= OnOperatingModeChanged;
        _offlineModeService.ModeChanged += OnOperatingModeChanged;

        if (!string.IsNullOrWhiteSpace(_eventId)
            && Photos.Count == 0)
        {
            _ = LoadPhotosAsync();
        }
    }

    // ---------------------------------------------------------
    // PAGE DISAPPEARING
    // ---------------------------------------------------------

    protected override void OnDisappearing()
    {
        _isPageActive = false;

        _offlineModeService.ModeChanged -= OnOperatingModeChanged;

        base.OnDisappearing();
    }

    // ---------------------------------------------------------
    // OPERATING MODE CHANGE
    // ---------------------------------------------------------

    private void OnOperatingModeChanged(
        object? sender,
        AppOperatingMode mode)
    {
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (!_isPageActive)
                return;

            if (_isLoading)
            {
                _reloadRequested = true;
                return;
            }

            await LoadPhotosAsync();
        });
    }

    // ---------------------------------------------------------
    // LOAD PHOTOS
    // ---------------------------------------------------------

    private async Task LoadPhotosAsync()
    {
        if (_isLoading)
        {
            _reloadRequested = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(_eventId))
        {
            await DisplayAlertAsync(
                "Event Photos",
                "The event ID is missing.",
                "OK");

            return;
        }

        _isLoading = true;

        LoadingLayout.IsVisible = true;
        EmptyLayout.IsVisible = false;
        PhotosCollectionView.IsVisible = false;

        PhotoCountLabel.Text = "Loading photos...";

        try
        {
            Photos.Clear();

            Directory.CreateDirectory(EventCacheDirectory);

            // -----------------------------------------------------
            // OFFLINE MODE
            // -----------------------------------------------------

            if (_offlineModeService.IsOfflineMode)
            {
                await LoadCachedPhotosAsync();
            }
            else
            {
                // -------------------------------------------------
                // ONLINE MODE - RETRIEVE PHOTO METADATA
                // -------------------------------------------------

                var photoItems = await _photoService.GetPhotosAsync(
                    "event",
                    _eventId);

                foreach (var photo in photoItems)
                {
                    string storagePath = photo.StoragePath;

                    if (string.IsNullOrWhiteSpace(storagePath))
                        continue;

                    string cachedFilePath =
                        GetCachedFilePath(storagePath);

                    string localImagePath = string.Empty;

                    // ---------------------------------------------
                    // REUSE EXISTING CACHED IMAGE
                    // ---------------------------------------------

                    if (File.Exists(cachedFilePath))
                    {
                        localImagePath = cachedFilePath;
                    }
                    else
                    {
                        // -----------------------------------------
                        // DOWNLOAD PHOTO
                        // -----------------------------------------

                        string signedUrl = photo.SignedUrl;

                        if (string.IsNullOrWhiteSpace(signedUrl))
                        {
                            signedUrl = await _photoService
                                .GetPhotoUrlAsync(storagePath);
                        }

                        if (!string.IsNullOrWhiteSpace(signedUrl))
                        {
                            try
                            {
                                byte[] imageBytes =
                                    await HttpClient.GetByteArrayAsync(
                                        signedUrl);

                                await File.WriteAllBytesAsync(
                                    cachedFilePath,
                                    imageBytes);

                                localImagePath = cachedFilePath;
                            }
                            catch (Exception downloadException)
                            {
                                System.Diagnostics.Debug.WriteLine(
                                    $"Photo cache download failed: " +
                                    $"{downloadException.Message}");
                            }
                        }
                    }

                    // ---------------------------------------------
                    // DISPLAY PHOTO
                    // ---------------------------------------------

                    if (!string.IsNullOrWhiteSpace(localImagePath))
                    {
                        Photos.Add(new GalleryPhoto
                        {
                            PhotoName = photo.Name,
                            StoragePath = storagePath,
                            ImageUrl = localImagePath
                        });
                    }
                }

                // -------------------------------------------------
                // SAVE LOCAL GALLERY MANIFEST
                // -------------------------------------------------

                await SavePhotoManifestAsync();
            }

            // -----------------------------------------------------
            // UPDATE GALLERY UI
            // -----------------------------------------------------

            UpdateGalleryDisplay();
        }
        catch (Exception ex)
        {
            PhotoCountLabel.Text = "Unable to load photos";

            await DisplayAlertAsync(
                "Gallery Error",
                $"Unable to retrieve event photos:\n\n{ex.Message}",
                "OK");

            EmptyLayout.IsVisible = true;
        }
        finally
        {
            LoadingLayout.IsVisible = false;

            _isLoading = false;

            // -----------------------------------------------------
            // PROCESS PENDING RELOAD
            // -----------------------------------------------------

            if (_reloadRequested && _isPageActive)
            {
                _reloadRequested = false;

                await LoadPhotosAsync();
            }
        }
    }

    // ---------------------------------------------------------
    // LOAD CACHED PHOTOS
    // ---------------------------------------------------------

    private async Task LoadCachedPhotosAsync()
    {
        if (!File.Exists(EventManifestPath))
        {
            PhotoCountLabel.Text = "No offline photos available";
            return;
        }

        string manifestJson =
            await File.ReadAllTextAsync(EventManifestPath);

        var cachedPhotos =
            JsonSerializer.Deserialize<List<CachedPhoto>>(manifestJson)
            ?? new List<CachedPhoto>();

        foreach (var cachedPhoto in cachedPhotos)
        {
            if (string.IsNullOrWhiteSpace(cachedPhoto.StoragePath))
                continue;

            string cachedFilePath =
                GetCachedFilePath(cachedPhoto.StoragePath);

            // Only display photos whose actual image file exists.
            if (!File.Exists(cachedFilePath))
                continue;

            Photos.Add(new GalleryPhoto
            {
                PhotoName = cachedPhoto.PhotoName,
                StoragePath = cachedPhoto.StoragePath,
                ImageUrl = cachedFilePath
            });
        }
    }

    // ---------------------------------------------------------
    // SAVE PHOTO MANIFEST
    // ---------------------------------------------------------

    private async Task SavePhotoManifestAsync()
    {
        var cachedPhotos = Photos
            .Select(photo => new CachedPhoto
            {
                PhotoName = photo.PhotoName,
                StoragePath = photo.StoragePath
            })
            .ToList();

        string manifestJson =
            JsonSerializer.Serialize(cachedPhotos);

        await File.WriteAllTextAsync(
            EventManifestPath,
            manifestJson);
    }

    // ---------------------------------------------------------
    // GET LOCAL CACHE FILE PATH
    // ---------------------------------------------------------

    private string GetCachedFilePath(string storagePath)
    {
        string extension = Path.GetExtension(storagePath);

        if (string.IsNullOrWhiteSpace(extension))
            extension = ".jpg";

        string fileName =
            Convert.ToHexString(
                System.Security.Cryptography.SHA256.HashData(
                    System.Text.Encoding.UTF8.GetBytes(storagePath)))
            + extension;

        return Path.Combine(EventCacheDirectory, fileName);
    }

    // ---------------------------------------------------------
    // UPDATE GALLERY DISPLAY
    // ---------------------------------------------------------

    private void UpdateGalleryDisplay()
    {
        int count = Photos.Count;

        PhotoCountLabel.Text =
            count == 1
                ? "1 photo"
                : $"{count} photos";

        PhotosCollectionView.IsVisible = count > 0;
        EmptyLayout.IsVisible = count == 0;

        if (count == 0)
        {
            PhotoCountLabel.Text =
                _offlineModeService.IsOfflineMode
                    ? "No cached photos available"
                    : "No event photos available";
        }
    }

    // ---------------------------------------------------------
    // REFRESH
    // ---------------------------------------------------------

    private async void OnRefreshClicked(object sender, EventArgs e)
    {
        await LoadPhotosAsync();
    }

    // ---------------------------------------------------------
    // PHOTO TAP
    // ---------------------------------------------------------

    private async void OnPhotoTapped(
        object sender,
        TappedEventArgs e)
    {
        if (sender is not Element element ||
            element.BindingContext is not GalleryPhoto photo)
        {
            return;
        }

        await Shell.Current.GoToAsync(
            nameof(FullScreenPhotoPage),
            true,
            new Dictionary<string, object>
            {
                ["PhotoUrl"] = photo.ImageUrl,
                ["PhotoName"] = photo.PhotoName
            });
    }

    // ---------------------------------------------------------
    // FILE NAME SANITISATION
    // ---------------------------------------------------------

    private static string SanitizeFileName(string value)
    {
        foreach (char invalidChar in Path.GetInvalidFileNameChars())
        {
            value = value.Replace(invalidChar, '_');
        }

        return value;
    }

    // ---------------------------------------------------------
    // CACHED PHOTO MANIFEST MODEL
    // ---------------------------------------------------------

    private sealed class CachedPhoto
    {
        public string PhotoName { get; set; } = string.Empty;

        public string StoragePath { get; set; } = string.Empty;
    }

    // ---------------------------------------------------------
    // PHOTO MODEL
    // ---------------------------------------------------------

    public sealed class GalleryPhoto
    {
        public string PhotoName { get; set; } = string.Empty;

        public string StoragePath { get; set; } = string.Empty;

        public string ImageUrl { get; set; } = string.Empty;
    }
}
