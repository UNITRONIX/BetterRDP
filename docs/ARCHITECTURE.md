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

Optionally, the `BetterRDP.Connector` service connects the host outbound to a BetterDesk server and exposes native RDP sessions to the BetterDesk web viewer. BetterDesk is not required for `mstsc` access and never opens an inbound path to the host. Details: [BETTERDESK-CONNECTOR.md](BETTERDESK-CONNECTOR.md).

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

Native payload lives under `native/BetterRDP.SessionEngine/`. The wrapper loads original `termsrv.dll` and patches it **in memory** only (disk `termsrv.dll` stays untouched). `DiskPatchGuard` refuses any Install/Enable path that would write `System32\termsrv.dll`. Before any write the native DLL: verifies `engine.integrity.json` SHA-256 for **both** DLL and INI beside itself, checks every planned patch range against PE image sections, then applies patches; on mid-write failure it rolls prior patches back and forwards `ServiceMain` without patches (safe single-session). It also refuses patches when `termsrv.dll` fails Authenticode; optional INI `*Old.x64` expected-bytes gates stop wrong-offset writes.

### Hardening (Authenticode + integrity)

| Control | Behavior |
| --- | --- |
| `engine.integrity.json` | Publish writes SHA-256 of **exactly** `BetterRDP.SessionEngine.dll` + `BetterRDP.SessionEngine.ini`. Install/Enable **block** on missing, unreadable, invalid, incomplete, surplus, or mismatched entries. Path traversal / non-leaf names are rejected. |
| Dev bypass | Missing manifest is allowed only when `BETTERRDP_ALLOW_DEV_ENGINE=1` (local unsigned builds). Release paths must ship the manifest. |
| Authenticode | `scripts/sign-release.ps1` (via publish) signs host + engine when `BETTERRDP_SIGN_THUMBPRINT` or `BETTERRDP_SIGN_PFX` is set; default RFC3161 timestamp is **HTTPS** `https://timestamp.sectigo.com` (DigiCert’s public TSA is HTTP-only), then `signtool verify` + `Get-AuthenticodeSignature`. If the DLL is signed validly, the manifest sets `requireSignature: true`. Force with `BETTERRDP_REQUIRE_SIGNED_ENGINE=1`. |
| Revocation | `AuthenticodeVerifier` prefers whole-chain revocation. **Revoked** certs fail trust. **CRL/OCSP unavailable** (offline) is reported separately and still counts as Trusted unless `BETTERRDP_REQUIRE_REVOCATION_CHECK=1` (owner decision: default allow offline install). |
| `termsrv.dll` trust | Collision scan uses `AuthenticodeResult.Trusted` only; publisher name is diagnostic. |
| Silnik → Integralność | Shows SHA-256 / Authenticode summary; mismatch/invalid marks health Unhealthy; missing manifest or untrusted signature Degraded. |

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
src/BetterRDP.WindowsHost/   WTS, TermService, firewall, users, settings, engine status, connector stores/DPAPI
src/BetterRDP.Connector/     outbound BetterDesk service, IronRDP bridge, Media Foundation H.264
src/BetterRDP.HostApp/       WinUI 3 shell
native/BetterRDP.SessionEngine/  ServiceDll wrapper + INI
tests/BetterRDP.Core.Tests/  exporter, session filtering, port lists, INI catalog
tests/BetterRDP.WindowsHost.Tests/  Windows host services, engine, ACL/DPAPI stores
tests/BetterRDP.Connector.Tests/    policy, input mapping, H.264/Media Foundation, error mapping
```

`BetterRDP.Core` does not call Windows APIs, so the session board, `.rdp` export, and INI catalog are unit-tested without a fake host. UI text comes from JSON language files in `src/BetterRDP.Core/Localization/`; the contract is [LANGUAGES.md](LANGUAGES.md).

## Services

- `ISessionMonitor` — `WTSEnumerateSessions`, query, disconnect, logoff, send message.
- `IHostRdpStatus` — `fDenyTSConnections`, `TermService`, NLA (`UserAuthentication`), listener port, inbound firewall rule, loopback connect probe.
- `IRdpHostControl` — enable/disable Remote Desktop (registry only; does not touch firewall), start TermService, set NLA, ensure inbound `BetterRDP (TCP-In)` rule for the current listener port (create or re-enable/update), read-only port diagnostics (`IPGlobalProperties.GetActiveTcpListeners()`).
- `IConnectionProfileExporter` — `.rdp` text with `prompt for credentials:i:1`. Passwords are never written. Host values with CR/LF are rejected.
- `IRdpUserDirectory` — members of the well-known group `S-1-5-32-555` (Remote Desktop Users, localized name). Also removes a member from the group (the Windows account stays), permanently deletes a local Windows account (`NetUserDel`; domain accounts, the signed-in user, and the last local administrator are rejected), creates a local account with a password and grants it the group (partial create returns both outcomes and supports grant-only retry), resets a local password, and looks an account up before adding it. Member rows carry local account flags from `NetUserGetInfo` level 1 (`UF_ACCOUNTDISABLE`, `UF_LOCKOUT`, `UF_PASSWORD_EXPIRED`, `UF_DONT_EXPIRE_PASSWD`) so the page can show enabled/disabled, locked-out, and confirmed password warnings. **`UF_PASSWORD_EXPIRED`** (without **`UF_DONT_EXPIRE_PASSWD`**) → password marked expired; **`UF_DONT_EXPIRE_PASSWD`** → never expires. Anything NetAPI does not confirm (including whether a password is set) is labeled **Niedostępny** — missing data is not “no password”. Domain accounts and nested group entries also show **Niedostępny** when local flags cannot be read. Passwords go straight into the `NetAPI` call, are never logged, and never appear in a `HostOperationException` message.
- `IRdpListenerConfig` — read/write `RDP-Tcp\PortNumber`, restart `TermService` and the services that depend on it.
- `ISessionHostEngine` — status/health; `InstallAsync` / `UninstallAsync` / `EnableAsync` / `DisableAsync`.
- `IAppLog` — daily logs under `%ProgramData%\BetterRDP\logs\`, one file per writer: `host-yyyyMMdd.log` for the GUI, `service-yyyyMMdd.log` for the service. Files older than 14 days are dropped on the first write of a new day. A process that cannot write there (no rights on the shared folder) keeps its logs under `%LocalAppData%\BetterRDP\logs\` instead of losing diagnostics; `DirectoryPath` always reports the folder actually in use. The service mirrors every warning and error into the Application event log (`WindowsEventLogSink`, source `BetterRDP`). ViewModel failures write `Error` entries and still surface the message in page `InfoBar`s. **Ustawienia** shows the folder path, opens Explorer, and lists recent errors.
- `IRdpBridge` — opens a local RDP session through IronRDP (`Devolutions.IronRdp`) against `127.0.0.1:<listener port>` using NLA/CredSSP, maps RDP graphics to H.264/Annex B with Media Foundation (hardware encoder when available, software fallback), and maps browser input JSON to RDP input. Passwords exist only in memory for the active connection and are never logged or persisted. The host engine must report `Ready` before a bridge session is allowed.
- `IHostPolicyStore` — `MachinePolicyStore` reads and writes `%ProgramData%\BetterRDP\policy.json`: the one copy the GUI edits and the service enforces. `%LOCALAPPDATA%` was not usable here because it resolves per account, so the elevated GUI and LocalSystem would have read two different files. Writes are `policy.json.<pid>.new` plus a same-directory move, a corrupt file degrades to defaults instead of throwing, and `PolicyValidator.Normalize` clamps every number on read **and** on write, so a hand-edited file cannot smuggle in a policy the UI would never offer. `Revision`, `UpdatedAtUtc` and `UpdatedBy` make an overwrite visible; a save based on a stale read returns `policy.warn.concurrentedit` rather than silently losing the other edit. `LegacyPolicyMigration` is only the explicit import path from the old per-user `AppSettings` idle values.
- `SessionPolicyEngine` (Core) — pure decision layer over `HostSession` snapshots plus `HostPolicy`: idle disconnect, idle logoff, max duration, attached-session cap, disconnected cleanup. It returns one `EnforcementDecision` per session, including suppressed ones (`Maintenance` / `Protected` / `TooYoung`), so a preview can show why nothing happened. Console sessions are never automatic candidates. Idle of a detached session is frozen at the disconnect moment, so detached sessions are aged by `DisconnectedUtc` instead. `BetterRDP.Service` runs `SessionPolicyWorker`, which loads `HostPolicy` from `MachinePolicyStore` and applies these decisions without needing the HostApp window.
- `SessionSafetyPolicy` (Core) — the gate for a manual action: hard `Block` for the operator's own session and the console session, `TypedConfirm` (type the target account name) for protected accounts, sessions that were active in the last 5 minutes, and the last attached RDP session; `SoftConfirm` otherwise.
- `DisconnectedBoard` (Core) — signed-in-but-detached RDP sessions, oldest detach first, which the main board hides on purpose.
- `BetterRDP.Service` — headless Windows service (`BetterRDP`, LocalSystem, Automatic). It starts with the system, before any logon, calls `TermService.EnsureRunning` on a timer and enforces the machine policy for idle RDP sessions. It does not open a window and does not install the session engine. The **Usługi** page manages its start mode and start/stop/restart. Closing the HostApp window or exiting from the tray never stops the services; they run independently of the UI.
- `BetterRDP.Connector` — BetterDesk connector service (`BetterRDP.Connector`, LocalSystem, delayed auto-start, depends on `TermService`). It keeps a signed WebSocket to the BetterDesk server, enforces parallel-session limits, allowed-account lists and login throttling, and disconnects Windows RDP sessions with `WTSDisconnectSession` when the viewer closes. A background cleanup worker logs off connector-generated RDP sessions (`BRDP` + 11 hex `ClientName`) 30 minutes after disconnect unless the user reconnects; console and ordinary `mstsc` sessions are never touched. The local screen is never locked or blocked; a local user and remote viewers can work at the same time. Paired configuration lives in `%ProgramData%\BetterRDP\BetterDesk.json`; the directory and files are ACL-restricted to SYSTEM and Administrators, and the P-256 identity key is protected with machine-scoped DPAPI. Base64 legacy configs are migrated to DPAPI on first load.

The app manifest requests administrator rights because disconnect, logoff, the listener port, and the local group require them. Session enumeration itself is a query.

## UI

WinUI 3, Mica, a left `NavigationView`, and session cards. The host is **single-instance**: a second launch redirects activation to the running process (`AppInstance`) and restores the main window instead of adding another tray icon.

`HostEventWatcher` polls sessions and engine health in the background (same interval as Sesje). Tray balloons fire for a new live RDP session, an RDP disconnect (or vanished live session), an engine health transition to Unhealthy / Degraded from Healthy, and a transition to an available engine payload update. The first snapshot is a baseline so startup does not spam. Toggle: **Ustawienia → Powiadomienia zasobnika**. The watcher is notification-only; idle policy and 30-minute connector cleanup run in the Windows services.

| Page | Contents |
| --- | --- |
| Sesje | User, id, state, console vs RDP, client address. Disconnect, logoff, message. |
| Użytkownicy | Remote Desktop Users with per-row status (`StatusHint`: role · state · hasło). Add an existing account, create a local account with a password (retry grant if group add fails), change a local password, remove a member from the group. |
| Połączenie | Status tiles, enable/disable RDP (enable leaves firewall unchanged; accent on **Włącz** when off), start TermService, NLA toggle, **Otwórz port w zaporze** when the configured TCP port lacks an active allow rule, read-only diagnostics, export `.rdp` / `mstsc`. Busy ops use `ProgressRing` + operation text (same pattern as Silnik) and refresh status after success or error. |
| Silnik | Capability, session limit, Windows state, collision scan, `termsrv` version, health, and the update state (current vs bundled payload). Enable / Disable / Install / Uninstall / Refresh; **Aktualizuj** appears only when the bundled payload is newer than the installed engine. |
| Usługi | Start mode (Automatic, Automatic delayed, Manual, Disabled), current state and Start / Stop / Restart for `BetterRDP` and `BetterRDP.Connector`. Connector stop/restart asks for confirmation because it drops remote sessions. |
| BetterDesk | Pairing (server address, pairing code, device name), host identity fingerprint/device ID with copy, connection/service/engine/active-session tiles, connector enabled toggle, max parallel sessions, allowed accounts, save/restart/unpair, last error and update time. |
| Ustawienia | Refresh interval, idle RDP disconnect (machine policy enforced by the service), tray notifications, theme, listener port, local logs. |

The board shows live logged-on sessions only (Active / Connected / Shadow, plus RDP still signing in). Local console and RDP both appear when a user is present. Listener, idle, disconnected, and empty console sign-in slots are hidden — they are not people. Optional idle disconnect (Settings) ends inactive RDP sessions after N minutes; the console is never auto-disconnected. Closing the HostApp window or choosing exit from the tray only closes the UI; services keep running and start with Windows by default.

## Package

The shipping build is a self-contained unpackaged `win-x64` executable (`scripts/publish-host.ps1`). An MSIX package cannot request `requireAdministrator`, so it is not the admin host package. `app.manifest` carries the elevation request.

The Windows installer is Inno Setup (`installer/BetterRDP.iss`, built by `scripts/build-installer.ps1`):

| Capability | Behavior |
| --- | --- |
| UAC | `PrivilegesRequired=admin` — Setup and the installed host both elevate. |
| Install dir | `%ProgramFiles%\BetterRDP` with the publish payload (including `Engine\` and `Connector\`). |
| Shortcuts | Start Menu always; optional desktop icon. |
| Autostart | Setup always installs both Windows services: `BetterRDP` (LocalSystem, Automatic) and `BetterRDP.Connector` (LocalSystem, delayed Automatic, depends on `TermService`). Upgrades preserve existing service start modes and only create missing services. Setup deletes the old per-user `HKCU\...\Run\BetterRDP` value. |
| Upgrade | Before copying files, Setup stops the host and both services; if `ServiceDll` points at `BetterRDP.SessionEngine.dll`, it restores stock `termsrv.dll` and restarts TermService so the DLL unlocks (avoids DeleteFile error 5). After install it re-links `ServiceDll` when the engine was previously enabled. |
| Uninstall | Add/Remove Programs; stops `BetterRDP.exe` and deletes both services, removes `%ProgramData%\BetterRDP\BetterDesk*.json`, restores stock `ServiceDll` in Inno `[Code]` (no PowerShell Bypass) when the engine was linked, restarts TermService (`net stop`/`net start`, logged), then removes files. `restore-termservice.ps1` remains as a manual recovery helper (not invoked by Setup). |

## Out of scope

- Auto-generating INI offsets after every Windows Update.
- A BetterDesk server implementation (BetterDesk is a separate project; BetterRDP ships only the host connector and uses the BetterDesk web viewer).
- Native desktop viewer pairing with BetterDesk (remote access is web-based for now).
- RemoteApp and RD Gateway.
