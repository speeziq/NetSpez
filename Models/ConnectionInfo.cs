using NetSpez.Services;
using NetSpez.ViewModels;

namespace NetSpez.Models;

// Represents one network connection (for example: firefox.exe talking to 142.250.1.1:443).
// It inherits from ViewModelBase so that fields which change over time, such as the
// connection state or the location, notify the UI automatically.
public sealed class ConnectionInfo : ViewModelBase
{
    private string _state = string.Empty;
    private string _country = "Looking up...";
    private string _city = string.Empty;
    private string _organization = string.Empty;

    // Fixed values, set once when the connection is first seen.
    // "required" forces the code that creates this object to set them,
    // so a connection can never exist with missing core data.
    public required string Protocol { get; init; }
    public required string LocalAddress { get; init; }
    public required int LocalPort { get; init; }
    public required string RemoteAddress { get; init; }
    public required int RemotePort { get; init; }
    public required int ProcessId { get; init; }
    public required string ProcessName { get; init; }

    // Values that can change while the connection is alive.
    // Setting State raises PropertyChanged, so the table updates on screen.
    public string State
    {
        get => _state;
        set => SetField(ref _state, value);
    }

    // Country of the remote address. When it changes, we also notify
    // "Location" because that combined text depends on Country.
    public string Country
    {
        get => _country;
        set
        {
            if (SetField(ref _country, value))
                RaisePropertyChanged(nameof(Location));
        }
    }

    // City of the remote address. Same as Country: changing it refreshes "Location".
    public string City
    {
        get => _city;
        set
        {
            if (SetField(ref _city, value))
                RaisePropertyChanged(nameof(Location));
        }
    }

    // The organization or ISP that owns the remote IP address (for example, "Google LLC").
    public string Organization
    {
        get => _organization;
        set => SetField(ref _organization, value);
    }

    // Combined "IP:port" text for the local side, shown in the table.
    public string Local => $"{LocalAddress}:{LocalPort}";

    // Combined "IP:port" text for the remote side, shown in the table.
    public string Remote => $"{RemoteAddress}:{RemotePort}";

    // Human-readable place, such as "Berlin, Germany" or just "Germany" when the city is unknown.
    public string Location => string.IsNullOrEmpty(City) ? Country : $"{City}, {Country}";

    // True when the remote address is on the public Internet (not your LAN or localhost).
    // The map uses this to choose the color of each line.
    public bool IsExternal => !NetworkHelper.IsPrivate(RemoteAddress);

    // A unique text key for this connection. The view model uses it to know whether
    // a connection was already seen in the previous refresh, so it does not get
    // added twice. The key includes the process ID so two apps using the same
    // endpoints still remain separate.
    public string Key => $"{Protocol}|{LocalAddress}:{LocalPort}|{RemoteAddress}:{RemotePort}|{ProcessId}";
}

// ============================================================
// MIT License | NetSpez
// Development: Speeziq & neyvex
// ============================================================
