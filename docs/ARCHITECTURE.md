# BetterRDP host architecture

BetterRDP Host is a desktop app installed only on the workstation that should serve more than one person. Connecting computers use the built-in Remote Desktop client (`mstsc` or Windows App). They do not install BetterRDP.

This milestone is the management shell and the Windows session APIs. It does not change the Windows concurrent-session limit.

## What happens when someone connects

```mermaid
sequenceDiagram
  participant Client as Client_mstsc
  participant Net as TCP_3389
  participant TermDD as TermDD_stack
  participant TermSvc as TermService
  participant Smss as SessionManager
  participant Sess as UserSession

  Client->>Net: Connect RDP
  Net->>TermDD: Accept listener
  TermDD->>TermSvc: New stack instance
  TermSvc->>Smss: Bind or create session
  Smss->>Sess: Winlogon / desktop WinSta0
  Note over Sess: SessionId, user profile, isolated namespace
  Client-->>Sess: Input, graphics, clipboard
  Sess-->>Client: RDP graphics and audio
```

| Layer | Role |
| --- | --- |
| Client | Standard RDP client. Connects to host and port (3389 by default) with NLA/TLS. |
| `TermService` and the RDP stack | Listen, negotiate, and attach the connection to a session. |
| Session (`SessionId`) | Its own interactive window station (`WinSta0`): logon, desktop, and processes tagged with that SessionId. |
| Console | The local keyboard and monitor. It is also a session id. |
| Windows Pro limit | One interactive session at a time. A second logon disconnects the previous one. Windows Server with Remote Desktop Services is the supported multi-session edition. |

The host app watches and manages those sessions through `wtsapi32`. It also shows whether Remote Desktop is enabled and writes a `.rdp` file the other person can open. Changing the concurrent-session limit is a future `ISessionHostEngine`. The v1 engine reports `NotInstalled`.

## Projects

```
src/BetterRDP.Core/          models and service interfaces
src/BetterRDP.WindowsHost/   WTS, TermService, firewall, users, settings
src/BetterRDP.HostApp/       WinUI 3 shell
tests/BetterRDP.Core.Tests/  exporter, session filtering, port lists
```

`BetterRDP.Core` does not call Windows APIs, so the session board and `.rdp` export are unit-tested with a fake `ISessionMonitor`.

## Services

- `ISessionMonitor` — `WTSEnumerateSessions`, query, disconnect, logoff, send message.
- `IHostRdpStatus` — `fDenyTSConnections`, `TermService`, NLA (`UserAuthentication`), listener port, inbound firewall rule, loopback connect probe.
- `IConnectionProfileExporter` — `.rdp` text with `prompt for credentials:i:1`. Passwords are never written.
- `IRdpUserDirectory` — members of the well-known group `S-1-5-32-555` (Remote Desktop Users, localized name).
- `IRdpListenerConfig` — read/write `RDP-Tcp\PortNumber`, restart `TermService` and the services that depend on it.
- `ISessionHostEngine` — stub. No `termsrv` modification.

The app manifest requests administrator rights because disconnect, logoff, the listener port, and the local group require them. Session enumeration itself is a query.

## UI

WinUI 3, Mica, a left `NavigationView`, and session cards:

| Page | Contents |
| --- | --- |
| Sesje | User, id, state, console vs RDP, client address. Disconnect, logoff, message. |
| Użytkownicy | Remote Desktop Users, plus add account. |
| Połączenie | Host status, export `.rdp`, copy `mstsc /v:`. |
| Silnik | Engine status placeholder. |
| Ustawienia | Refresh interval, per-user startup, theme, listener port. |

Listener, idle, and empty disconnected sessions are hidden. They are not people. A disconnected session that still has a user stays on the board so it can be logged off.

## Package

The shipping build is a self-contained unpackaged `win-x64` executable (`scripts/publish-host.ps1`). An MSIX package cannot request `requireAdministrator`, so it is not the admin host package. `app.manifest` carries the elevation request.

## Out of scope

- Lifting the Pro concurrent-session limit.
- A web portal or a client install on connecting PCs.
- RemoteApp, RD Gateway, HTML5 RDP.
- BetterDesk.
