using System.Collections.ObjectModel;
using System.Linq;
using Avalonia.Threading;
using NetSpez.Models;
using NetSpez.Services;

namespace NetSpez.ViewModels;

// The main brain of the app. Every few seconds it asks the operating system for the
// current connections, adds new ones, removes closed ones, and starts background
// location lookups for new remote addresses. The UI binds to its public properties.
public sealed class MainViewModel : ViewModelBase, IDisposable
{
    // Fast lookup table: connection key -> connection object.
    private readonly Dictionary<string, ConnectionInfo> _byKey = new();

    // Timer that triggers a refresh on the UI thread every 3 seconds.
    private readonly DispatcherTimer _timer;

    // Cancellation source used to stop all background work when the window closes.
    private readonly CancellationTokenSource _cts = new();

    // True while a refresh is running, so refreshes never overlap.
    private bool _busy;

    private string _status = "Starting...";
    private ConnectionInfo? _selected;
    private int _totalCount;
    private int _externalCount;

    // The list shown in the table. ObservableCollection tells the DataGrid
    // about every Add and Remove so rows appear and disappear live.
    public ObservableCollection<ConnectionInfo> Connections { get; } = new();

    // Raised after every successful refresh. The window listens to it and
    // redraws the network map with the latest data.
    public event EventHandler? Refreshed;

    // Text in the header that says when the data was last updated, or shows an error.
    public string Status
    {
        get => _status;
        private set => SetField(ref _status, value);
    }

    // The row the user clicked in the table. The details panel binds to it.
    public ConnectionInfo? Selected
    {
        get => _selected;
        set => SetField(ref _selected, value);
    }

    // Total number of connections currently listed.
    public int TotalCount
    {
        get => _totalCount;
        private set => SetField(ref _totalCount, value);
    }

    // Number of connections going to public (external) addresses.
    public int ExternalCount
    {
        get => _externalCount;
        private set => SetField(ref _externalCount, value);
    }

    // Creates the view model, starts the 3-second timer, and runs the first refresh
    // immediately so the user does not wait 3 seconds for the first data.
    // The "_ =" discards the Task on purpose: RefreshAsync handles its own errors.
    public MainViewModel()
    {
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _timer.Tick += (_, _) => _ = RefreshAsync();
        _timer.Start();

        _ = RefreshAsync();
    }

    // One full refresh cycle:
    //   1. Read the current connections from the OS.
    //   2. Update the state of connections we already know.
    //   3. Add new connections and start a location lookup for each one.
    //   4. Remove connections that no longer exist.
    //   5. Update the counters, the status text, and notify the map.
    // The "_busy" flag stops a new cycle from starting if netstat/ss is slow.
    private async Task RefreshAsync()
    {
        if (_busy) return;
        _busy = true;

        try
        {
            var latest = await ConnectionService.GetConnectionsAsync(_cts.Token);
            var currentKeys = new HashSet<string>();

            foreach (var item in latest)
            {
                // Skip duplicates inside the same snapshot.
                if (!currentKeys.Add(item.Key))
                    continue;

                // Already known: only refresh the state text (ESTABLISHED, TIME_WAIT, ...).
                if (_byKey.TryGetValue(item.Key, out var existing))
                {
                    existing.State = item.State;
                    continue;
                }

                // New connection: store it, show it, and look up its location in the background.
                _byKey[item.Key] = item;
                Connections.Add(item);
                _ = LookupLocationAsync(item);
            }

            // Walk backwards so RemoveAt does not shift the indexes we still need.
            // Anything not present in the latest snapshot has been closed.
            for (var i = Connections.Count - 1; i >= 0; i--)
            {
                var old = Connections[i];
                if (currentKeys.Contains(old.Key))
                    continue;

                _byKey.Remove(old.Key);
                Connections.RemoveAt(i);
            }

            TotalCount = Connections.Count;
            ExternalCount = Connections.Count(c => c.IsExternal);
            Status = $"Last update: {DateTime.Now:HH:mm:ss}";
            Refreshed?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException)
        {
            // Expected when the window closes and the token is cancelled.
        }
        catch (Exception ex)
        {
            // Show the error in the header instead of crashing the app.
            Status = $"Error: {ex.Message}";
        }
        finally
        {
            _busy = false;
        }
    }

    // Looks up the country, city, and owner of a remote address using GeoService.
    // It runs in the background. Because the lookup happens on another thread,
    // the result is written back to the connection through the UI thread (Dispatcher.Post),
    // which keeps Avalonia's rule: UI objects change only on the UI thread.
    private async Task LookupLocationAsync(ConnectionInfo item)
    {
        try
        {
            var geo = await GeoService.LookupAsync(item.RemoteAddress, _cts.Token);

            Dispatcher.UIThread.Post(() =>
            {
                item.Country = geo.Country;
                item.City = geo.City;
                item.Organization = geo.Organization;
            });
        }
        catch (OperationCanceledException)
        {
            // The app is closing, so ignore the lookup.
        }
    }

    // Stops the timer and cancels all pending work. Called when the main window closes.
    // Using IDisposable makes the cleanup explicit and easy to find.
    public void Dispose()
    {
        _timer.Stop();
        _cts.Cancel();
    }
}

// ============================================================
// MIT License | NetSpez
// Development: Speeziq & neyvex
// ============================================================
