# Host app test checklist

Automated:

```powershell
dotnet test BetterRDP.sln
dotnet build src\BetterRDP.HostApp\BetterRDP.HostApp.csproj -c Release
powershell -File scripts\publish-host.ps1
powershell -File scripts\build-installer.ps1
```

### Local WinUI build (WMC9999 on pl-PL)

On a Polish Windows locale, `dotnet build` of the HostApp can fail with XamlCompiler `WMC9999` (missing `ErrorMessages.resources` for the UI culture). CI already builds HostApp with Visual Studio MSBuild; do not change that. For a local CLI build on this machine, force invariant globalization for the session:

```powershell
$env:DOTNET_CLI_UI_LANGUAGE = "en"
$env:DOTNET_SYSTEM_GLOBALIZATION_INVARIANT = "1"
dotnet build src\BetterRDP.HostApp\BetterRDP.HostApp.csproj -c Release
```

`dotnet test` (Core / WindowsHost) does not need that setting. Clear the variables afterward if you want normal UI culture again: `Remove-Item Env:DOTNET_SYSTEM_GLOBALIZATION_INVARIANT, Env:DOTNET_CLI_UI_LANGUAGE`.

Covered by `dotnet test` (no `mstsc`):

| Area | What |
| --- | --- |
| Engine status | `Evaluate` matrix: NotInstalled / Disabled / Ready / Unsupported / Conflicted, session-limit flags, missing DLL/INI, leftover warnings |
| Engine hardening | DiskPatchGuard (never write System32 `termsrv.dll`), integrity manifest SHA-256 trusted/mismatch, Deploy blocked without manifest / incomplete file set, CR/LF host rejected in `.rdp` export |
| Collision scanner | Foreign ServiceDll, leftover RDP Wrapper paths, termsrv backup / trust signals |
| Multi-session board | Console + two concurrent RDP cards; disconnected RDP kept for logoff; listen/idle hidden |
| Session watch | Second RDP connect while first stays; one disconnect / forced logoff while sibling stays |
| Live Windows | `WTSEnumerateSessions` + visible board, host status/diagnose, live engine capability ↔ session limit, collision scan, `termsrv` FileVersion |

Still manual below: real RDP logons, UI clicks, Install/Enable/Disable against TermService, installer UAC.

The publish folder is `artifacts\host` (`BetterRDP.exe`, `BetterRDP.Service.exe`, `BetterRDP.lnk`). The installer is `artifacts\setup\BetterRDP-Setup-<version>.exe`. Run `BetterRDP.exe` from an elevated prompt (the manifest asks for administrator). Windows shows a UAC prompt. The service starts as LocalSystem and does not prompt at boot.

## Installer

1. Run `BetterRDP-Setup-*.exe` and accept the UAC prompt.
2. Confirm install under `%ProgramFiles%\BetterRDP` and a Start Menu shortcut.
3. Confirm Setup always installs both services: `BetterRDP` (Automatic) and `BetterRDP.Connector` (Delayed Automatic, depends on `TermService`), `HKCU\...\Run\BetterRDP` is absent, and **Usługi** shows both statuses and start modes. Closing the HostApp window or choosing exit from the tray closes only the UI; both services keep running. Upgrading over a previous install preserves the configured start modes and does not recreate existing services.
4. With the desktop task checked, confirm a Desktop shortcut.
5. After enabling the engine on **Silnik**, uninstall from Apps & features: confirm UAC, `ServiceDll` returns to stock `termsrv.dll`, TermService is running, and `%ProgramFiles%\BetterRDP` is gone.

## GitHub Actions

| Workflow | What it runs | Where |
| --- | --- | --- |
| CI / Core tests | Session board / multi-session watch, protocol mapping, `.rdp` export, port lists, INI + integrity manifest | `ubuntu-latest` |
| CI / Windows host | The same plus live WTS/board, host status, engine Evaluate/hardening/collisions, then a Release build of the WinUI app and the Inno Setup EXE artifact | `windows-latest` |
| Security / NuGet advisories | `dotnet list package --vulnerable`. High and critical advisories fail the job (`NU1903`, `NU1904`) | `ubuntu-latest`, also every Monday |
| Security / Dependency review | Blocks a pull request that adds a known vulnerable package | pull requests |
| Dependabot | Opens weekly update PRs for NuGet and Actions | GitHub |
| Security / CodeQL | C# analysis of the solution build | `windows-latest`, also every Monday |

The interactive checklist below stays manual. Actions cannot click through the elevated WinUI window or complete an `mstsc` logon.

## One Remote Desktop client

1. On **Połączenie**, if Pulpit zdalny shows **Wyłączony**, use **Włącz** (accent). Confirm firewall is unchanged until **Otwórz port w zaporze**. Confirm disable asks for confirmation. If TermService is stopped, **Uruchom TermService** starts it (Settings still has restart). Toggle NLA and confirm the tile matches. Run **Uruchom diagnostykę** (read-only summary; uses `GetActiveTcpListeners` for listen check). While an action runs, confirm `ProgressRing` + progress text appear and buttons stay disabled; after success **or** error the tiles refresh. Firewall button should be disabled when the Zapora tile already shows **Zezwala**.
2. Start BetterRDP. Confirm **Sesje** lists the console session and marks it as "Ta sesja".
2a. Close the window to tray (one tray icon). Launch `BetterRDP.exe` again — no second tray icon; the existing window restores. Exit from the tray and confirm `BetterRDP` and `BetterRDP.Connector` remain running.
2b. With **Powiadomienia zasobnika** on (Ustawienia), hide the window to tray. A new RDP logon should show a balloon **Nowa sesja RDP**; disconnect should show **Sesja rozłączona**. An engine health drop (e.g. stop TermService while Ready) should show **Błąd silnika**. When a newer bundled engine payload becomes available, a tray balloon should announce it; no update button appears while the bundled version matches the installed engine.
3. From another Windows PC, or from a second local account with `mstsc /v:<host>`, sign in with an account that is an administrator or a member of Remote Desktop Users.
4. On Windows Pro without the engine ServiceDll, the new logon may disconnect the console. The **Silnik** page should show **Nie zainstalowany**, health **Niesprawny**, and **Zainstaluj** enabled (requires `artifacts\host\Engine\BetterRDP.SessionEngine.dll` from `build.ps1` + publish).
5. Confirm the new session appears as **Pulpit zdalny** with the client address, without installing anything on the client.
6. Send a message and confirm it shows inside the remote session.
7. Disconnect. The card should disappear from **Sesje** (the Windows session may stay signed in during the cleanup grace period; disconnected slots are hidden).
8. Log off that session from Task Manager / `logoff` if needed and confirm it does not reappear.
8a. With idle disconnect enabled (Ustawienia, default 30 min), leave an RDP session idle past the timeout — the **BetterRDP** service should disconnect it even when the HostApp window is closed; console sessions stay.
8b. BetterDesk connector session: close the viewer or revoke the device, wait 30 minutes without reconnecting — `BetterRDP.Connector` should log off the generated `BRDP...` RDP session. Reconnect within the grace period and confirm the session is not logged off; console and ordinary `mstsc` sessions must remain untouched.
9. On **Połączenie**, export a `.rdp` file and copy the `mstsc` command. Open the file on the client and confirm it asks for a password and does not contain one.
10. **Operator / Podgląd**: app starts in viewer — session action menu hidden; Silnik/Połączenie/Użytkownicy/Ustawienia mutations blocked. Unlock via nav footer CredUI → Operator; after unlock, session menu and mutations work; **Zablokuj** or ~10 min idle returns to Podgląd.
11. On **Użytkownicy** (Operator):
    1. **Utwórz nowe konto lokalne**: name `rdptest`, matching passwords. The account appears on the list with **Włączone** (row `StatusHint`) and can sign in with `mstsc`.
    2. Mismatched passwords show "Hasła nie są identyczne" and nothing is created.
    3. **Dodaj istniejące konto** with a name that does not exist → readable "Nie znaleziono konta" message (domain-looking names mention DC / `DOMENA\konto`).
    4. **Dodaj istniejące konto** with an account already in the group → "jest już w grupie" message.
    5. Add an existing enabled local account (not an administrator) and confirm it appears with **Włączone** and can sign in via `mstsc`. Where NetAPI does not confirm expiry, the row shows **hasło: Niedostępny** (not an empty password line).
    6. Add a disabled local account: the row shows **Wyłączone** plus the caution line about failed RDP logon.
    7. **Zapisz zmiany**: toggle enable / password-never-expires / role on a local account and save; refresh confirms.
    8. **Zmień hasło…** on a local account; sign in from `mstsc` with the new password, then confirm the old one fails.
    9. **Usuń z grupy RDP…** on a local account: confirm the dialog, the row disappears, and the Windows account still exists (`lusrmgr.msc` / `net user`).
    10. Confirm the host log at `%ProgramData%\BetterRDP\logs\host-*.log` (falling back to `%LocalAppData%\BetterRDP\logs` when the shared folder is not writable) contains no password text after create/password steps.
    11. Domain account in the group (if any) shows **Konto domenowe**, **hasło: Niedostępny**, no password/role save; InfoBar about AD. Adding `DOMENA\user` with Administrator composer role still grants RDP only (no local admin error).
    12. If create succeeds but group add fails: both InfoBars show the outcomes; **Ponów dodanie do grupy** retries without recreating the account.
12. On **Ustawienia** (Operator), change the refresh interval and confirm the session list follows it. Do not restart TermService unless you intend to drop live connections. Confirm **Logi lokalne** shows the folder in use (`%ProgramData%\BetterRDP\logs` when elevated), **Otwórz folder logów** works, and a failed action (e.g. bad port apply without rights) appears in the recent-error list and in `host-yyyyMMdd.log`. The service writes `service-yyyyMMdd.log` in the same folder and mirrors warnings and errors to the Application event log (source `BetterRDP`); ordinary users must not be able to read either log.
13. On **Silnik** (Operator), after a published build with the native DLL: **Zainstaluj** → **Gotowy** or **Build nieobsługiwany**; health lists TermService / ServiceDll / INI / Build; **Integralność** shows SHA-256 (Authenticode if signed); limit shows wyłączony; **Kolizje: Brak**.
14. **Wyłącz** → status **Wyłączony (bezpieczny WU)**, **Stan Windows: Przywrócony**, limit 1 sesja, pliki zostają; `ServiceDll` = termsrv; TermService działa. **Włącz** restores wrapper without `IOException` sharing violation on `BetterRDP.SessionEngine.dll`.
15. **Odinstaluj** usuwa pliki (w tym `windows-state.json`) i wraca do **Nie zainstalowany** przy stock `termsrv`.
16. With RDP Wrapper (or another `ServiceDll`) still linked: Silnik shows **Kolizja z innym wrapperem**, Install/Enable disabled or error; after uninstalling the foreign wrapper, **Kolizje: Brak** and Install works. Leftover `Program Files\RDP Wrapper` alone → ostrzeżenie (Degraded), not hard Conflicted.
17. After publish, tamper `artifacts\host\Engine\BetterRDP.SessionEngine.dll` (or the installed copy while `engine.integrity.json` stays unchanged) — **Zainstaluj/Włącz** must refuse with a SHA-256 mismatch.
