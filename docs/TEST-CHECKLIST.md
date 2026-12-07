# Host app test checklist

Automated:

```powershell
dotnet test BetterRDP.sln
dotnet build src\BetterRDP.HostApp\BetterRDP.HostApp.csproj -c Release
powershell -File scripts\publish-host.ps1
```

The publish folder is `artifacts\host` (`BetterRDP.exe` + `BetterRDP.lnk`). Run `BetterRDP.exe` from an elevated prompt (the manifest asks for administrator). Windows shows a UAC prompt.

## GitHub Actions

| Workflow | What it runs | Where |
| --- | --- | --- |
| CI / Core tests | Session filtering, protocol mapping, `.rdp` export, port lists | `ubuntu-latest` |
| CI / Windows host | The same tests plus live `WTSEnumerateSessions`, host status, and engine status, then a Release build of the WinUI app | `windows-latest` |
| Security / NuGet advisories | `dotnet list package --vulnerable`. High and critical advisories fail the job (`NU1903`, `NU1904`) | `ubuntu-latest`, also every Monday |
| Security / Dependency review | Blocks a pull request that adds a known vulnerable package | pull requests |
| Dependabot | Opens weekly update PRs for NuGet and Actions | GitHub |
| Security / CodeQL | C# analysis of the solution build | `windows-latest`, also every Monday |

The interactive checklist below stays manual. Actions cannot click through the elevated WinUI window or complete an `mstsc` logon.

## One Remote Desktop client

1. On the host, use **Połączenie → Włącz** if Remote Desktop is off (firewall stays unchanged). Use **Otwórz port w zaporze** when the Zapora tile shows no rule or a disabled BetterRDP rule; confirm the tile flips to Zezwala. Optionally toggle NLA and run **Uruchom diagnostykę**.
2. Start BetterRDP. Confirm **Sesje** lists the console session and marks it as "Ta sesja".
2a. Close the window to tray (one tray icon). Launch `BetterRDP.exe` again — no second tray icon; the existing window restores.
3. From another Windows PC, or from a second local account with `mstsc /v:<host>`, sign in with an account that is an administrator or a member of Remote Desktop Users.
4. On Windows Pro without the engine ServiceDll, the new logon may disconnect the console. The **Silnik** page should show **Nie zainstalowany**, health **Niesprawny**, and **Zainstaluj** enabled (requires `artifacts\host\Engine\BetterRDP.SessionEngine.dll` from `build.ps1` + publish).
5. Confirm the new session appears as **Pulpit zdalny** with the client address, without installing anything on the client.
6. Send a message and confirm it shows inside the remote session.
7. Disconnect. The card should move to **Rozłączona** (the session stays signed in).
8. Log off that session and confirm the card disappears.
9. On **Połączenie**, export a `.rdp` file and copy the `mstsc` command. Open the file on the client and confirm it asks for a password and does not contain one. After Enable / firewall / NLA actions, confirm status tiles refresh.
10. On **Użytkownicy**, add a local account and confirm it appears. That account can then be used from `mstsc`.
11. On **Ustawienia**, change the refresh interval and confirm the session list follows it. Do not restart TermService unless you intend to drop live connections.
12. On **Silnik**, after a published build with the native DLL: **Zainstaluj** → **Gotowy** or **Build nieobsługiwany**; health lists TermService / ServiceDll / INI / Build; limit shows wyłączony.
13. **Wyłącz** → status **Wyłączony (bezpieczny WU)**, limit z powrotem 1 sesja, pliki w Program Files zostają. **Włącz** przywraca wrapper bez pełnej reinstalacji.
14. **Odinstaluj** usuwa pliki i wraca do **Nie zainstalowany**.
