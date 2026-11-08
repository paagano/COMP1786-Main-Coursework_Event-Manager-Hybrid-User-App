using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Maui.Controls;

namespace EventManagerHybridApp.Views;

public partial class FullScreenPhotoPage : ContentPage, IQueryAttributable
{
    private string _photoUrl = string.Empty;
    private string _photoName = "Photo";

    public FullScreenPhotoPage()
    {
        InitializeComponent();
    }

    // ---------------------------------------------------------
    // RECEIVE PHOTO INFORMATION FROM GALLERIES
    // ---------------------------------------------------------

    public void ApplyQueryAttributes(IDictionary<string, object> query)
    {
        if (query.TryGetValue("PhotoUrl", out object? photoUrl))
        {
            _photoUrl = photoUrl?.ToString() ?? string.Empty;
        }

        if (query.TryGetValue("PhotoName", out object? photoName))
        {
            _photoName = photoName?.ToString() ?? "Photo";
        }

        PhotoTitleLabel.Text = _photoName;

        LoadPhoto();
    }

    // ---------------------------------------------------------
    // LOAD PHOTO
    // ---------------------------------------------------------

    private void LoadPhoto()
    {
        if (string.IsNullOrWhiteSpace(_photoUrl))
        {
            PhotoErrorLabel.Text = "Photo URL is missing.";
            PhotoErrorLabel.IsVisible = true;
            FullScreenImage.IsVisible = false;
            return;
        }

        try
        {
            PhotoErrorLabel.IsVisible = false;

            PhotoLoadingIndicator.IsVisible = true;
            PhotoLoadingIndicator.IsRunning = true;

            // -----------------------------------------------------
            // DETERMINE IMAGE SOURCE
            // -----------------------------------------------------
            // LOCAL FILE:
            // Load cached image from device storage.
            //
            // REMOTE URL:
            // Load Supabase signed URL.
            // -----------------------------------------------------

            if (IsLocalImagePath(_photoUrl))
            {
                if (!File.Exists(_photoUrl))
                {
                    throw new FileNotFoundException(
                        "The cached photo could not be found.",
                        _photoUrl);
                }

                FullScreenImage.Source =
                    ImageSource.FromFile(_photoUrl);
            }
            else
            {
                if (!Uri.TryCreate(
                        _photoUrl,
                        UriKind.Absolute,
                        out Uri? photoUri)
                    || (photoUri.Scheme != Uri.UriSchemeHttp
                        && photoUri.Scheme != Uri.UriSchemeHttps))
                {
                    throw new InvalidOperationException(
                        "The photo URL is invalid.");
                }

                FullScreenImage.Source =
                    ImageSource.FromUri(photoUri);
            }

            FullScreenImage.IsVisible = true;
        }
        catch (Exception ex)
        {
            FullScreenImage.IsVisible = false;

            PhotoErrorLabel.Text =
                $"Unable to load photo:\n{ex.Message}";

            PhotoErrorLabel.IsVisible = true;
        }
        finally
        {
            PhotoLoadingIndicator.IsRunning = false;
            PhotoLoadingIndicator.IsVisible = false;
        }
    }

    // ---------------------------------------------------------
    // DETERMINE WHETHER IMAGE PATH IS LOCAL
    // ---------------------------------------------------------

    private static bool IsLocalImagePath(string value)
    {
        // Cached gallery images are supplied as absolute file paths.
        // Supabase photos are supplied as HTTP/HTTPS URLs.

        if (string.IsNullOrWhiteSpace(value))
            return false;

        if (value.StartsWith(
                "file://",
                StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !Uri.TryCreate(
            value,
            UriKind.Absolute,
            out Uri? uri)
            || uri.Scheme == Uri.UriSchemeFile;
    }

    // ---------------------------------------------------------
    // BACK NAVIGATION
    // ---------------------------------------------------------

    private async void OnBackClicked(object sender, EventArgs e)
    {
        await Shell.Current.GoToAsync("..");
    }
}
