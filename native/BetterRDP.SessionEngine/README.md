# BetterRDP.SessionEngine

x64 `ServiceDll` wrapper for `TermService`. Loads the original `System32\termsrv.dll` and applies in-memory patches described in `BetterRDP.SessionEngine.ini` (RDPWrap-compatible keys). Never writes `termsrv.dll` on disk. Refuses patches when Authenticode on `termsrv.dll` fails; optional `*Old.x64` expected bytes block wrong-offset writes.

## Build

Requires Visual Studio Build Tools with the MSVC x64 toolchain:

```powershell
powershell -File native\BetterRDP.SessionEngine\build.ps1
```

Output: `bin\x64\Release\BetterRDP.SessionEngine.dll`

## Publish

`scripts/publish-host.ps1` copies `Engine\` (INI, NOTICE, and the DLL when built) next to `BetterRDP.exe`.

## Host app

The **Silnik** page installs this payload into `%ProgramFiles%\BetterRDP\Engine\`, enables/disables `ServiceDll` (disable restores stock `termsrv.dll` without deleting files — safe before Windows Update), and can uninstall. Status shows capability, session limit, collision scan vs other RDP wrappers, `termsrv` version, and a health check.

## License

GPL-3 as part of BetterRDP. See `NOTICE` for Apache-2.0 attribution to the RDP Wrapper architecture.
