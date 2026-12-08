# BetterRDP

<div align="center">

<img src="docs/assets/readme/hero.png" alt="BetterRDP — Multiple RDP sessions on one PC" width="100%">

<br>

![License](https://img.shields.io/badge/license-GPL--3.0-blue.svg)
![Platform](https://img.shields.io/badge/Windows-10%20%2F%2011%20Pro-0078D6.svg)

</div>

> **Official BetterRDP repository.** This is the original project by [@UNITRONIX](https://github.com/UNITRONIX):
> [`github.com/UNITRONIX/BetterRDP`](https://github.com/UNITRONIX/BetterRDP).
>
> A sibling of [BetterDesk](https://github.com/UNITRONIX/BetterDesk).

BetterRDP makes **multiple simultaneous Remote Desktop sessions** possible on **Windows 10 Pro and Windows 11 Pro**. Several people can work on the same machine at the same time, without the usual built-in session limits.

## Host manager

The desktop app in [`src/BetterRDP.HostApp`](src/BetterRDP.HostApp) is installed on the multi-user workstation. Connecting PCs use the built-in Remote Desktop client and do not install BetterRDP.

Admin deployment (install, Pro requirements, troubleshooting): [docs/ADMIN-DEPLOYMENT.md](docs/ADMIN-DEPLOYMENT.md). Architecture and the manual session checklist: [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), [docs/TEST-CHECKLIST.md](docs/TEST-CHECKLIST.md). UI languages and how to add one: [docs/LANGUAGES.md](docs/LANGUAGES.md).

```powershell
dotnet test BetterRDP.sln
dotnet run --project src/BetterRDP.HostApp
powershell -File scripts/publish-host.ps1
powershell -File scripts/build-installer.ps1
```

If the HostApp XamlCompiler fails locally with `WMC9999` on a Polish locale, use the invariant-globalization command in [docs/TEST-CHECKLIST.md](docs/TEST-CHECKLIST.md#local-winui-build-wmc9999-on-pl-pl). CI is already covered.

`scripts/build-installer.ps1` publishes the host and builds `artifacts/setup/BetterRDP-Setup-<version>.exe` (Inno Setup, UAC, Start Menu / optional desktop shortcut, optional Windows service autostart, Add/Remove Programs uninstall that restores stock `termsrv` if the engine was linked). Requires [Inno Setup](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`).

CI (`windows` job) builds the native engine, publishes the host, compiles the Setup EXE, and uploads a **BetterRDP-Setup** artifact on every push/PR to `dev`/`main`.

**Versioning is owned by GitHub Actions**, not local builds. The repo-root `VERSION` file is the single source of truth. Run [Release](.github/workflows/release.yml) via **Actions → Release → Run workflow**:

| Branch | Default bump (`auto`) | GitHub Release |
|--------|------------------------|----------------|
| `dev`  | minor → `X.Y.0`        | pre-release    |
| `main` | major → `X.0.0`        | stable         |

Use **`patch`** for hotfixes on `main` (ship a fix without a full major release). Do not edit `VERSION` in feature commits.

The host app manages sessions, users, and connection files. The **Silnik** page installs the concurrent-session engine, safely enables/disables the session limit (stock `termsrv.dll` for Windows Update without deleting files), and shows Ready / Disabled / NotInstalled / Unsupported plus a health check. Native wrapper sources live under `native/BetterRDP.SessionEngine/`.

Day-to-day work and test commits go on `dev`. `main` stays the default branch and holds stable releases, updated by merging `dev`. After a stable release, merge `main` back into `dev` so `VERSION` stays aligned.

---

## Why BetterRDP

### Concurrent RDP sessions

<img src="docs/assets/readme/feature-concurrent-rdp.png" alt="Concurrent RDP sessions" width="100%">

Keep more than one Remote Desktop session open on a single Windows host.

### Many people, one machine

<img src="docs/assets/readme/feature-multi-user.png" alt="Many people, one machine" width="100%">

Each person signs in to their own session and can work at the same time.

### Windows 10 / 11 Pro

<img src="docs/assets/readme/feature-windows-pro.png" alt="Built for Windows 10 and 11 Pro" width="100%">

Aimed at computers running Windows 10 Pro or Windows 11 Pro.

### No built-in session ceiling

<img src="docs/assets/readme/feature-no-session-limit.png" alt="No built-in session ceiling" width="100%">

Lifts the system restriction that normally blocks extra concurrent RDP logons.

---

## Related

[BetterDesk](https://github.com/UNITRONIX/BetterDesk) — self-hosted remote desktop server and web console.

---

## License

[GNU GPL v3](LICENSE)

---

## Support

- [Discord](https://discord.gg/MPp9hyyG97)
- [GitHub Issues](https://github.com/UNITRONIX/BetterRDP/issues)
