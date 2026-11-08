using System;
using System.Threading.Tasks;

using EventManagerHybridApp.Services;

namespace EventManagerHybridApp;

public partial class App : Application
{
    private readonly AppShell _appShell;

    public App(AppShell appShell)
    {
        InitializeComponent();

        _appShell = appShell;

        // ---------------------------------------------------------
        // INITIALISE LOCAL SQLITE DATABASE
        // ---------------------------------------------------------

        Task.Run(async () =>
        {
            try
            {
                await AppDatabase.Instance.InitializeAsync();

                System.Diagnostics.Debug.WriteLine(
                    "Local SQLite database initialised successfully.");
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"SQLite database initialisation failed: {ex}");
            }
        });
    }

    // ---------------------------------------------------------
    // APPLICATION WINDOW
    // ---------------------------------------------------------

    protected override Window CreateWindow(
        IActivationState? activationState)
    {
        return new Window(_appShell);
    }
}
