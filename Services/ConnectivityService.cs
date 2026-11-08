using System;
using Microsoft.Maui.Networking;

namespace EventManagerHybridApp.Services;

public class ConnectivityService : IDisposable
{
    private bool _disposed;

    public NetworkAccess CurrentNetworkAccess =>
        Connectivity.Current.NetworkAccess;

    public bool IsInternetAvailable =>
        CurrentNetworkAccess == NetworkAccess.Internet;

    public bool IsNetworkConnected =>
        CurrentNetworkAccess != NetworkAccess.None;

    public event EventHandler<ConnectivityChangedEventArgs>?
        ConnectivityChanged;

    public ConnectivityService()
    {
        Connectivity.Current.ConnectivityChanged +=
            OnConnectivityChanged;

        LogConnectivity("SERVICE INITIALIZED");
    }

    private void OnConnectivityChanged(
        object? sender,
        ConnectivityChangedEventArgs e)
    {
        System.Diagnostics.Debug.WriteLine(
            "========== CONNECTIVITY CHANGED ==========");

        System.Diagnostics.Debug.WriteLine(
            $"NetworkAccess: {e.NetworkAccess}");

        System.Diagnostics.Debug.WriteLine(
            $"ConnectionProfiles: {string.Join(", ", e.ConnectionProfiles)}");

        LogConnectivity("AFTER CONNECTIVITY CHANGE");

        ConnectivityChanged?.Invoke(this, e);
    }

    private void LogConnectivity(string source)
    {
        System.Diagnostics.Debug.WriteLine(
            $"========== {source} ==========");

        System.Diagnostics.Debug.WriteLine(
            $"NetworkAccess: {Connectivity.Current.NetworkAccess}");

        System.Diagnostics.Debug.WriteLine(
            $"ConnectionProfiles: {string.Join(", ", Connectivity.Current.ConnectionProfiles)}");

        System.Diagnostics.Debug.WriteLine(
            $"IsInternetAvailable: {IsInternetAvailable}");

        System.Diagnostics.Debug.WriteLine(
            $"IsNetworkConnected: {IsNetworkConnected}");
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        Connectivity.Current.ConnectivityChanged -=
            OnConnectivityChanged;

        _disposed = true;
    }
}
