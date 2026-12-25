# Third-party notices

BetterRDP bundles or links the following third-party components. All are used under
permissive licenses compatible with the project license. No BetterDesk-Client or
RustDesk AGPL source code is included; the BetterDesk integration in this repository
is original code built on the packages below.

| Component | Version | License | Usage |
| --- | --- | --- | --- |
| Devolutions.IronRdp | 2026.10.29 | MIT OR Apache-2.0 | Managed C# bindings and native IronRDP library used by `BetterRDP.Connector` for local RDP sessions. |
| Vortice.MediaFoundation | 3.9.0 | MIT | Media Foundation interop used for H.264 encoding. |
| Vortice.DirectX | 3.9.0 | MIT | Transitive dependency of Vortice.MediaFoundation. |
| Vortice.Mathematics | 2.1.0 | MIT | Transitive dependency of Vortice.DirectX. |
| SharpGen.Runtime / SharpGen.Runtime.COM | 2.4.2-beta | MIT | Transitive COM interop dependency of Vortice packages. |
| System.Text.Json | 9.0.1 | MIT | Transitive dependency of SharpGen.Runtime. |

Full license texts are distributed by the respective NuGet packages and project
repositories.
