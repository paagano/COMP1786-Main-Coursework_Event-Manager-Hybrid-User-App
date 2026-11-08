using Microsoft.Extensions.Logging;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.LifecycleEvents;

using Plugin.Firebase.Auth;
using Plugin.Firebase.Core.Platforms.Android;
using Plugin.Firebase.Firestore;

using EventManagerHybridApp.Services;
using EventManagerHybridApp.Views;

namespace EventManagerHybridApp;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();

        // ---------------------------------------------------------
        // MAUI APPLICATION
        // ---------------------------------------------------------

        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont(
                    "OpenSans-Regular.ttf",
                    "OpenSansRegular");

                fonts.AddFont(
                    "OpenSans-Semibold.ttf",
                    "OpenSansSemibold");
            });

        // ---------------------------------------------------------
        // FIREBASE INITIALIZATION
        // ---------------------------------------------------------

        RegisterFirebaseServices(builder);

        // ---------------------------------------------------------
        // APPLICATION SERVICES
        // ---------------------------------------------------------

        // Firebase services
        builder.Services.AddSingleton<FirebaseService>();

        // Supabase photo service
        builder.Services.AddSingleton<SupabasePhotoService>();

        // Network connectivity monitoring
        builder.Services.AddSingleton<ConnectivityService>();

        // Offline / Online operating mode management
        builder.Services.AddSingleton<OfflineModeService>();

        // ---------------------------------------------------------
        // SQLITE DATABASE
        // ---------------------------------------------------------

        builder.Services.AddSingleton<AppDatabase>(
            _ => AppDatabase.Instance);

        // ---------------------------------------------------------
        // DATA REPOSITORIES
        // ---------------------------------------------------------

        builder.Services.AddSingleton<EventRepository>();
        builder.Services.AddSingleton<SessionRepository>();

        // ---------------------------------------------------------
        // APPLICATION PAGES
        // ---------------------------------------------------------

        builder.Services.AddTransient<MainPage>();
        builder.Services.AddTransient<EventDetailsPage>();
        builder.Services.AddTransient<SessionsPage>();

        // ---------------------------------------------------------
        // PHOTO GALLERY PAGES
        // ---------------------------------------------------------

        builder.Services.AddTransient<EventGalleryPage>();
        builder.Services.AddTransient<SessionGalleryPage>();
        builder.Services.AddTransient<FullScreenPhotoPage>();

        // ---------------------------------------------------------
        // APPLICATION SHELL
        // ---------------------------------------------------------

        builder.Services.AddSingleton<AppShell>();

        // ---------------------------------------------------------
        // DEBUG LOGGING
        // ---------------------------------------------------------

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }

    // ---------------------------------------------------------
    // FIREBASE SERVICES REGISTRATION
    // ---------------------------------------------------------

    private static void RegisterFirebaseServices(
        MauiAppBuilder builder)
    {
        // Firebase lifecycle initialization
        builder.ConfigureLifecycleEvents(events =>
        {
#if ANDROID
            events.AddAndroid(android =>
                android.OnCreate((activity, _) =>
                {
                    CrossFirebase.Initialize(
                        activity,
                        () => Platform.CurrentActivity);
                }));
#endif
        });

        // ---------------------------------------------------------
        // FIREBASE AUTHENTICATION
        // ---------------------------------------------------------

        builder.Services.AddSingleton(
            _ => CrossFirebaseAuth.Current);

        // ---------------------------------------------------------
        // FIREBASE FIRESTORE
        // ---------------------------------------------------------

        builder.Services.AddSingleton(
            _ => CrossFirebaseFirestore.Current);
    }
}
