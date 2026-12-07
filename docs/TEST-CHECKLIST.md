# Host app test checklist

Automated:

```powershell
dotnet test BetterRDP.sln
dotnet build src\BetterRDP.HostApp\BetterRDP.HostApp.csproj -c Release
powershell -File scripts\publish-host.ps1
powershell -File scripts\build-installer.ps1
```

Covered by `dotnet test` (no `mstsc`):

| Area | What |
| --- | --- |
| Engine status | `Evaluate` matrix: NotInstalled / Disabled / Ready / Unsupported / Conflicted, session-limit flags, missing DLL/INI, leftover warnings |
| Engine hardening | DiskPatchGuard (never write System32 `termsrv.dll`), integrity manifest SHA-256 trusted/mismatch |
| Collision scanner | Foreign ServiceDll, leftover RDP Wrapper paths, termsrv backup / trust signals |
| Multi-session board | Console + two concurrent RDP cards; disconnected RDP kept for logoff; listen/idle hidden |
| Session watch | Second RDP connect while first stays; one disconnect / forced logoff while sibling stays |
| Live Windows | `WTSEnumerateSessions` + visible board, host status/diagnose, live engine capability ↔ session limit, collision scan, `termsrv` FileVersion |

Still manual below: real RDP logons, UI clicks, Install/Enable/Disable against TermService, installer UAC.

The publish folder is `artifacts\host` (`BetterRDP.exe` + `BetterRDP.lnk`). The installer is `artifacts\setup\BetterRDP-Setup-<version>.exe`. Run `BetterRDP.exe` from an elevated prompt (the manifest asks for administrator). Windows shows a UAC prompt.

## Installer

1. Run `BetterRDP-Setup-*.exe` and accept the UAC prompt.
2. Confirm install under `%ProgramFiles%\BetterRDP` and a Start Menu shortcut.
3. With **Uruchom przy logowaniu** checked, confirm `HKCU\...\Run\BetterRDP` and that **Ustawienia** shows autostart on.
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

1. On the host, open Windows Settings and turn Remote Desktop on if the Połączenie page says it is off.
2. Start BetterRDP. Confirm **Sesje** lists the console session and marks it as "Ta sesja".
2a. Close the window to tray (one tray icon). Launch `BetterRDP.exe` again — no second tray icon; the existing window restores.
2b. With **Powiadomienia zasobnika** on (Ustawienia), hide the window to tray. A new RDP logon should show a balloon **Nowa sesja RDP**; disconnect should show **Sesja rozłączona**. An engine health drop (e.g. stop TermService while Ready) should show **Błąd silnika**.
3. From another Windows PC, or from a second local account with `mstsc /v:<host>`, sign in with an account that is an administrator or a member of Remote Desktop Users.
4. On Windows Pro without the engine ServiceDll, the new logon may disconnect the console. The **Silnik** page should show **Nie zainstalowany**, health **Niesprawny**, and **Zainstaluj** enabled (requires `artifacts\host\Engine\BetterRDP.SessionEngine.dll` from `build.ps1` + publish).
5. Confirm the new session appears as **Pulpit zdalny** with the client address, without installing anything on the client.
6. Send a message and confirm it shows inside the remote session.
7. Disconnect. The card should move to **Rozłączona** (the session stays signed in).
8. Log off that session and confirm the card disappears.
9. On **Połączenie**, export a `.rdp` file and copy the `mstsc` command. Open the file on the client and confirm it asks for a password and does not contain one.
10. On **Użytkownicy**:
    1. **Utwórz nowe konto lokalne**: name `rdptest`, matching passwords. The account appears on the list with **Włączone** and can sign in with `mstsc`.
    2. Mismatched passwords show "Hasła nie są identyczne" and nothing is created.
    3. **Dodaj istniejące konto** with a name that does not exist → readable "Nie znaleziono konta" message.
    4. **Dodaj istniejące konto** with an account already in the group → "jest już w grupie" message.
    5. Add an existing enabled local account (not an administrator) and confirm it appears with **Włączone** and can sign in via `mstsc`.
    6. Add a disabled local account: the row shows **Wyłączone** plus the caution line about failed RDP logon.
    7. **Zmień hasło…** on a local account; sign in from `mstsc` with the new password, then confirm the old one fails.
    8. **Usuń z grupy RDP…** on a local account: confirm the dialog, the row disappears, and the Windows account still exists (`lusrmgr.msc` / `net user`).
    9. Confirm the local log at `%LocalAppData%\BetterRDP\logs` contains no password text after steps 1, 2, and 7.
    10. Domain account in the group (if any) shows **Konto domenowe** and has no **Zmień hasło** action.
11. On **Ustawienia**, change the refresh interval and confirm the session list follows it. Do not restart TermService unless you intend to drop live connections. Confirm **Logi lokalne** shows `%LocalAppData%\BetterRDP\logs`, **Otwórz folder logów** works, and a failed action (e.g. bad port apply without rights) appears in the recent-error list and in `host-yyyyMMdd.log`.
12. On **Silnik**, after a published build with the native DLL: **Zainstaluj** → **Gotowy** or **Build nieobsługiwany**; health lists TermService / ServiceDll / INI / Build; **Integralność** shows SHA-256 (Authenticode if signed); limit shows wyłączony; **Kolizje: Brak**.
13. **Wyłącz** → status **Wyłączony (bezpieczny WU)**, **Stan Windows: Przywrócony**, limit 1 sesja, pliki zostają; `ServiceDll` = termsrv; TermService działa. **Włącz** przywraca wrapper.
14. **Odinstaluj** usuwa pliki (w tym `windows-state.json`) i wraca do **Nie zainstalowany** przy stock `termsrv`.
15. With RDP Wrapper (or another `ServiceDll`) still linked: Silnik shows **Kolizja z innym wrapperem**, Install/Enable disabled or error; after uninstalling the foreign wrapper, **Kolizje: Brak** and Install works. Leftover `Program Files\RDP Wrapper` alone → ostrzeżenie (Degraded), not hard Conflicted.
16. After publish, tamper `artifacts\host\Engine\BetterRDP.SessionEngine.dll` (or the installed copy while `engine.integrity.json` stays unchanged) — **Zainstaluj/Włącz** must refuse with a SHA-256 mismatch.
