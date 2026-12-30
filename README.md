<h1 align="center">NetSpez</h1>

<p align="center">
  <b>See which apps on your computer are connected, and where they go.</b>
</p>

<p align="center">
  <img src="https://img.shields.io/badge/.NET-8.0-512BD4" alt=".NET 8"/>
  <img src="https://img.shields.io/badge/UI-Avalonia%2011-8B5CF6" alt="Avalonia 11"/>
  <img src="https://img.shields.io/badge/platform-Windows%20%7C%20Linux-0EA5E9" alt="Windows and Linux"/>
  <img src="https://img.shields.io/badge/license-MIT-22C55E" alt="MIT License"/>
  <img src="https://img.shields.io/badge/status-early%20development-F59E0B" alt="Early development"/>
</p>

<p align="center">
  <a href="#features">Features</a> ·
  <a href="#getting-started">Getting started</a> ·
  <a href="#using-the-map">Using the map</a> ·
  <a href="#how-it-works">How it works</a> ·
  <a href="#privacy">Privacy</a>
</p>


---

## Why NetSpez

Command-line tools such as `netstat` print long lists of addresses and process IDs. NetSpez turns that output into a live picture: your computer in the middle, every remote address around it, and the application behind each connection.

```text
┌──────────────────────────────────────────────────────────────────────┐
│  NetSpez                                  5 connections · 4 internet │
├──────────────────────────────────────────────────────────────────────┤
│                                 ( ◯ )                                │
│  [ printer ]───────┐           ┌──────┐           ┌───────[ browser ]──( )──( )
│  192.168.1.20      ├───────────┤  PC  ├───────────┤       203.0.113.10
│  [ file share ]────┘           └──────┘           └───────[ chat app ]
│  192.168.1.5                                              198.51.100.7
├──────────────────────────────────────────────────────────────────────┤
│  Application     Protocol    Remote                  State           │
│  browser         TCP         203.0.113.10:443        ESTABLISHED     │
│  chat app        TCP         198.51.100.7:443        ESTABLISHED     │
└──────────────────────────────────────────────────────────────────────┘
```

<p align="center"><sub>Illustration with example data</sub></p>

## Features

| | |
|---|---|
| **Live monitoring** | Active connections, refreshed every 3 seconds |
| **Visual map** | One card per remote address, with an icon for every extra connection |
| **App identification** | Process name and PID for each connection |
| **Location and owner** | Country, city, and organization of public IP addresses |
| **State colors** | Established, connecting, closing, and UDP at a glance |
| **Details and table** | Select a card or a row to inspect and copy its details |

## Getting started

### Requirements

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Windows 10/11, or Linux with the `ss` tool (package `iproute2`)

### Run from source

```bash
git clone https://github.com/<your-user>/NetSpez.git
cd NetSpez
dotnet run
```

On **Windows**, NetSpez asks for administrator rights (UAC), so run this from an elevated terminal or start Visual Studio as administrator.

On **Linux**, run with `sudo` to see the names of processes owned by other users.

### Build a single executable

```bash
# Windows
dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true

# Linux
dotnet publish -c Release -r linux-x64 --self-contained -p:PublishSingleFile=true
```

The output is in `bin/Release/net8.0/<runtime>/publish/`.

## Using the map

| Action | Result |
|---|---|
| Drag the background | Move the map |
| Mouse wheel | Zoom in or out |
| Double-click | Reset the view |
| Hover a card | Show connection details |
| Click a card | Select it in the table and the details panel |

The map shows up to 16 remote addresses. The table always lists every connection.

| Line color | Meaning |
|---|---|
| Green | Established |
| Amber | Connecting |
| Gray | Closing or waiting |
| Blue | UDP |

Card borders are **amber** for Internet addresses and **green** for your local network.

## How it works

```mermaid
flowchart LR
    OS([netstat / ss]):::sys --> CS[ConnectionService]:::core
    CS --> VM[MainViewModel]:::core
    VM --> MAP[Network map]:::ui
    VM --> TB[Table and details]:::ui
    VM <--> GS[GeoService]:::geo
    GS <--> API([ipwho.is]):::geo

    classDef sys fill:#334155,stroke:#94A3B8,color:#fff
    classDef core fill:#1D4ED8,stroke:#38BDF8,color:#fff
    classDef ui fill:#15803D,stroke:#22C55E,color:#fff
    classDef geo fill:#B45309,stroke:#F59E0B,color:#fff
```

### One refresh cycle

```mermaid
sequenceDiagram
    participant App as NetSpez
    participant OS as System
    participant Geo as ipwho.is
    loop Every 3 seconds
        App->>OS: Read active connections
        OS-->>App: Addresses and process IDs
        opt New public address
            App->>Geo: Where is it, and who owns it?
            Geo-->>App: Country, city, owner
        end
        App->>App: Update map and table
    end
```

## Project structure

```
NetSpez/
├── Controls/      Network map
├── Models/        Connection data
├── Services/      Connection reading, IP helpers, location lookup
├── ViewModels/    Application logic
├── assets/        Logo, icon, banner
├── app.manifest   Administrator rights on Windows
└── MainWindow.axaml
```

## Privacy

- Public remote IP addresses are sent to [ipwho.is](https://ipwho.is) over HTTPS to find their location and owner.
- Private and local addresses are never sent.
- NetSpez does not save your connections to disk.
- Blur IP addresses, your user name, and your computer name before sharing screenshots.

## Limitations

- NetSpez **monitors only**. It does not block traffic and is not a firewall or antivirus.
- Location data is approximate, and lookups can fail when the service limits requests.
- Very short connections may open and close between two refreshes.
- macOS is not supported yet.

## Roadmap

- [ ] Search and filter
- [ ] Export to CSV
- [ ] Reverse DNS names
- [ ] Alerts for new destinations
- [ ] macOS support

## Contributing

Issues and pull requests are welcome. For large changes, please open an issue first.

## License

Released under the [MIT License](LICENSE).

---

<p align="center">Developed by <b>Speeziq & neyvex</b></p>
