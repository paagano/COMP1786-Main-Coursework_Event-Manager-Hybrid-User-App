using Microsoft.Extensions.Logging;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.LifecycleEvents;
using Plugin.Firebase.Auth;
using Plugin.Firebase.Core.Platforms.Android;
using Plugin.Firebase.Firestore;
using EventManagerHybridApp.Services;

namespace EventManagerHybridApp;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();

        builder
            .UseMauiApp<App>()
            .ConfigureFonts(fonts =>
            {
                fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
                fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
            });

        RegisterFirebaseServices(builder);

        // Register FirebaseService explicitly
        builder.Services.AddSingleton<FirebaseService>();

#if DEBUG
        builder.Logging.AddDebug();
#endif

        return builder.Build();
    }

    private static void RegisterFirebaseServices(
        MauiAppBuilder builder)
    {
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

        // Firebase Authentication
        builder.Services.AddSingleton(
            _ => CrossFirebaseAuth.Current);

        // Firebase Firestore
        builder.Services.AddSingleton(
            _ => CrossFirebaseFirestore.Current);
    }
}
