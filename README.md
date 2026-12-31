<p align="center">
  <img src="assets/banner.svg" alt="NetSpez" width="100%"/>
</p>

## Overview

NetSpez shows the connections your computer is making, right now. Each remote endpoint is plotted around a drawing of your machine, so you can see at a glance:

- **Where the connection goes:** country and city of the remote address.
- **Who owns it:** the organization or ISP behind the IP address.
- **Which application is behind it:** the process that opened the connection.

Orange lines lead to public Internet addresses. Green lines lead to devices on your local network.

## Features

- Live list of active TCP and UDP connections, refreshed every 3 seconds
- Visual map of your machine with remote endpoints arranged around it
- Geographic and ownership lookup for remote IP addresses (cached in memory)
- Process identification: which app opened each connection
- Details panel for the selected connection
- Dark theme built with the Fluent design system
- Cross-platform desktop UI powered by Avalonia

## Platform support

| Platform | Status |
|----------|--------|
| Windows  | Supported (uses `netstat -ano`) |
| Linux    | Supported (uses `ss -tunap`) |
| macOS    | Not yet supported |

## Screenshot

<p align="center">
  
  <img width="1280" height="800" alt="preview" src="https://github.com/user-attachments/assets/b4dc464c-cbab-4f17-9615-98c9a7434004" />
</p>

## Getting started

### Requirements

- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Windows 10/11 or a modern Linux distribution

### Build and run

```bash
git clone https://github.com/speeziq/NetSpez.git
cd NetSpez
dotnet restore
dotnet run
```

> **Note:** On Windows NetSpez asks for administrator rights (UAC). Run it from an elevated terminal or Visual Studio. On Linux, use `sudo` to see all process names.

## Project structure

```
NetSpez/
├── Models/            Data models (ConnectionInfo)
├── ViewModels/        Application logic and data binding
├── Services/          OS commands, IP helpers, geolocation
├── Controls/          Custom map control
├── assets/            Logo and other static files
├── App.axaml(.cs)     Application startup and theme
├── MainWindow.axaml   Main window layout
└── Program.cs         Entry point
```

## How it works

1. `ConnectionService` runs `netstat` (Windows) or `ss` (Linux) and parses the output.
2. `MainViewModel` compares the new list with the previous one, adding, updating, and removing connections.
3. `GeoService` looks up the location and owner of each new public IP address in the background.
4. `NetworkMap` draws the result around a representation of your machine.

## Privacy note

Public IP addresses of your connections are sent to [ipwho.is](https://ipwho.is) to get location and ownership data. Private and local addresses are never sent anywhere.

## Roadmap

- [ ] macOS support
- [ ] Filter by process, protocol, or state
- [ ] Export the current view to CSV
- [ ] Reverse DNS names for remote hosts
- [ ] Alerts for new connections to unknown countries

## Contributing

Contributions are welcome. Please open an issue first to discuss larger changes, then send a pull request.

## License

Released under the [MIT License](LICENSE).

## Development

Developed by **Speeziq & neyvex**.

## Contact us

Discord : ** @speeziq , @neyveex **
