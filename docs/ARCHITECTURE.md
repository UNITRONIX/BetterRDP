# BetterRDP host architecture

BetterRDP Host is a desktop app installed only on the workstation that should serve more than one person. Connecting computers use the built-in Remote Desktop client (`mstsc` or Windows App). They do not install BetterRDP.

Admin-facing install, Windows Pro requirements, and troubleshooting: [ADMIN-DEPLOYMENT.md](ADMIN-DEPLOYMENT.md).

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
| Windows Pro limit | One interactive session at a time unless the BetterRDP session engine is installed and Ready. Windows Server with Remote Desktop Services is the supported multi-session edition. |

The host app watches and manages those sessions through `wtsapi32`. It also shows whether Remote Desktop is enabled and writes a `.rdp` file the other person can open.

## Session engine (concurrent RDP)

`ISessionHostEngine` reports whether the BetterRDP ServiceDll wrapper is active and whether the Windows single-session limit is lifted:

| Capability | Meaning |
| --- | --- |
| `NotInstalled` | No engine files under Program Files; stock `termsrv.dll`. |
| `Disabled` | Engine files present, but `ServiceDll` is stock `termsrv.dll` — **safe for Windows Update**; single-session limit applies. |
| `Conflicted` | Another RDP/termsrv wrapper or on-disk patch blocks BetterRDP (Install/Enable refused). |
| `Unsupported` | Our wrapper is linked, but INI has no section for the current `termsrv.dll` FileVersion. |
| `Ready` | Wrapper linked + matching INI section; session limit lifted. |

**Collision scan** (Silnik → Kolizje) runs on every status refresh:

| Signal | Severity | Effect |
| --- | --- | --- |
| `ServiceDll` points at a non-BetterRDP / non-`termsrv` DLL (e.g. `rdpwrap.dll`) | Blocking | `Conflicted`; Install/Enable throw |
| Backup copies of `termsrv.dll` in System32, or untrusted CompanyName without valid trust | Blocking | Same |
| Leftover RDP Wrapper files under Program Files / ProgramData | Warning | Status stays usable; health Degraded; Install still allowed |

Native payload lives under `native/BetterRDP.SessionEngine/`. The wrapper loads original `termsrv.dll` and patches it **in memory** only (disk `termsrv.dll` stays untouched). `DiskPatchGuard` refuses any Install/Enable path that would write `System32\termsrv.dll`. The native DLL also refuses in-memory patches when `termsrv.dll` fails Authenticode, and optional INI `*Old.x64` expected-bytes gates stop wrong-offset writes.

### Hardening (Authenticode + integrity)

| Control | Behavior |
| --- | --- |
| `engine.integrity.json` | Publish writes SHA-256 of DLL+INI. Install/Enable fail on mismatch/invalid manifest. |
| Authenticode | `scripts/sign-release.ps1` (via publish) signs host + engine when `BETTERRDP_SIGN_THUMBPRINT` or `BETTERRDP_SIGN_PFX` is set. If the DLL is signed validly, the manifest sets `requireSignature: true`. Force with `BETTERRDP_REQUIRE_SIGNED_ENGINE=1`. |
| Silnik → Integralność | Shows SHA-256 / Authenticode summary; mismatch marks health Unhealthy. |

**Silnik** actions:

| Action | Effect |
| --- | --- |
| Install | Verify integrity (+ signature if required) → copy payload → Program Files, set `ServiceDll`, restart TermService (limit lifted). |
| Enable | Point `ServiceDll` at installed wrapper (files must exist); optional refresh from publish payload after the same integrity gates. |
| Disable | Restore **captured** pre-engine `ServiceDll` (from `windows-state.json`), restart TermService, **verify** ServiceDll + running service — **keep files**. Use before Windows Update. |
| Uninstall | Same Windows restore + verify, then delete engine files (including the state snapshot). |

Before the first Install/Enable, BetterRDP writes `%ProgramFiles%\BetterRDP\Engine\windows-state.json` with the original `ServiceDll` path and registry value kind. Disable/Uninstall restore that snapshot instead of assuming a hard-coded path.

Status includes health check (TermService, ServiceDll, DLL/INI, build, integrity), whether the session limit is lifted, and whether Windows state is restored.

Build the native DLL with `native/BetterRDP.SessionEngine/build.ps1` (VS C++ x64 tools). `scripts/publish-host.ps1` copies `Engine\`, optionally signs, and writes `engine.integrity.json` next to `BetterRDP.exe`.

## Projects

```
src/BetterRDP.Core/          models, service interfaces, INI catalog
src/BetterRDP.WindowsHost/   WTS, TermService, firewall, users, settings, engine status
src/BetterRDP.HostApp/       WinUI 3 shell
native/BetterRDP.SessionEngine/  ServiceDll wrapper + INI
tests/BetterRDP.Core.Tests/  exporter, session filtering, port lists, INI catalog
```

`BetterRDP.Core` does not call Windows APIs, so the session board, `.rdp` export, and INI catalog are unit-tested without a fake host.

## Services

- `ISessionMonitor` — `WTSEnumerateSessions`, query, disconnect, logoff, send message.
- `IHostRdpStatus` — `fDenyTSConnections`, `TermService`, NLA (`UserAuthentication`), listener port, inbound firewall rule, loopback connect probe.
- `IRdpHostControl` — enable/disable Remote Desktop (registry only; does not touch firewall), set NLA, ensure inbound `BetterRDP (TCP-In)` rule for the current listener port (create or re-enable/update), port diagnostics.
- `IConnectionProfileExporter` — `.rdp` text with `prompt for credentials:i:1`. Passwords are never written.
- `IRdpUserDirectory` — members of the well-known group `S-1-5-32-555` (Remote Desktop Users, localized name). Also removes a member from the group (the Windows account stays), creates a local account with a password and grants it the group, resets a local password, and looks an account up before adding it. Member rows carry local account flags from `NetUserGetInfo` level 1 (`UF_ACCOUNTDISABLE`, `UF_LOCKOUT`, `UF_PASSWORD_EXPIRED`, `UF_DONT_EXPIRE_PASSWD`) so the page can show enabled/disabled, locked-out, and password warnings. Passwords go straight into the `NetAPI` call, are never logged, and never appear in a `HostOperationException` message.
- `IRdpListenerConfig` — read/write `RDP-Tcp\PortNumber`, restart `TermService` and the services that depend on it.
- `ISessionHostEngine` — status/health; `InstallAsync` / `UninstallAsync` / `EnableAsync` / `DisableAsync`.
- `IAppLog` — local daily logs under `%LocalAppData%\BetterRDP\logs\` (`host-yyyyMMdd.log`). ViewModel failures write `Error` entries and still surface the message in page `InfoBar`s. **Ustawienia** shows the folder path, opens Explorer, and lists recent errors.

The app manifest requests administrator rights because disconnect, logoff, the listener port, and the local group require them. Session enumeration itself is a query.

## UI

WinUI 3, Mica, a left `NavigationView`, and session cards. The host is **single-instance**: a second launch redirects activation to the running process (`AppInstance`) and restores the main window instead of adding another tray icon.

`HostEventWatcher` polls sessions and engine health in the background (same interval as Sesje). Tray balloons fire for a new live RDP session, an RDP disconnect (or vanished live session), and an engine health transition to Unhealthy / Degraded from Healthy. The first snapshot is a baseline so startup does not spam. Toggle: **Ustawienia → Powiadomienia zasobnika**.

| Page | Contents |
| --- | --- |
| Sesje | User, id, state, console vs RDP, client address. Disconnect, logoff, message. |
| Użytkownicy | Remote Desktop Users with per-account status (enabled/disabled, locked, password warnings). Add an existing account, create a local account with a password, change a local password, remove a member from the group. |
| Połączenie | Host status, export `.rdp`, copy `mstsc /v:`. |
| Silnik | Capability, session limit, Windows state, collision scan, `termsrv` version, health. Enable / Disable / Install / Uninstall / Refresh. |
| Ustawienia | Refresh interval, per-user startup, tray notifications, theme, listener port, local logs. |

Listener, idle, and empty disconnected sessions are hidden. They are not people. A disconnected session that still has a user stays on the board so it can be logged off.

## Package

The shipping build is a self-contained unpackaged `win-x64` executable (`scripts/publish-host.ps1`). An MSIX package cannot request `requireAdministrator`, so it is not the admin host package. `app.manifest` carries the elevation request.

The Windows installer is Inno Setup (`installer/BetterRDP.iss`, built by `scripts/build-installer.ps1`):

| Capability | Behavior |
| --- | --- |
| UAC | `PrivilegesRequired=admin` — Setup and the installed host both elevate. |
| Install dir | `%ProgramFiles%\BetterRDP` with the publish payload (including `Engine\`). |
| Shortcuts | Start Menu always; optional desktop icon. |
| Autostart | Optional HKCU `Run\BetterRDP` (same key the Settings page uses). |
| Uninstall | Add/Remove Programs; stops `BetterRDP.exe`, restores stock `ServiceDll` via `restore-termservice.ps1` when the engine was linked, then removes files. |

## Out of scope

- Auto-generating INI offsets after every Windows Update.
- A web portal or a client install on connecting PCs.
- RemoteApp, RD Gateway, HTML5 RDP.
- BetterDesk.
