# BetterDesk connector (BetterRDP host side)

The connector is an optional Windows service (`BetterRDP.Connector`) that opens an
outbound WebSocket to a BetterDesk server and exposes native Windows RDP sessions
to the BetterDesk web viewer. The host never accepts inbound traffic from BetterDesk.
Standard `mstsc` / port 3389 access stays independent.

## Requirements

- The BetterDesk server must run with `BETTERRDP_ENABLED=true`. With the default
  `false`, pairing, device info, agent and viewer routes answer `503 betterrdp_disabled`.
- BetterRDP host engine capability must be `Ready` (parallel sessions enabled). Other
  capabilities fail the session with `engine_not_ready` before credentials are used.
- Windows Remote Desktop must be enabled with NLA and a valid listener on
  `127.0.0.1:<RDP port>` (read from the RDP-Tcp registry listener configuration).
- Browser: a Chromium-based browser with WebCodecs H.264 support.

## Pairing

1. Enable `BETTERRDP_ENABLED=true` on the BetterDesk server and create a short pairing
   code in the BetterDesk console (**Pairing** → **New code**). The pairing page always
   explains the BetterRDP flow and shows whether the integration is enabled, disabled
   or missing a usable API address; when enabled it also shows the BetterRDP host API
   address (the public server host with the Go API port, for example
   `http://78.31.94.73:21114`).
2. On the host, open **BetterDesk** in the BetterRDP HostApp, enter the server **API**
   address (not the console address), the pairing code and a device name, and click
   **Pair**. Alternatively:

   ```powershell
   BetterRDP.Connector.exe --pair http://78.31.94.73:21114 CODE "Lab PC"
   ```

   The host generates a P-256 identity key (or reuses the existing key when re-pairing)
   and calls `POST /api/betterrdp/pair` with the device id, name and base64 SPKI public
   key. The server consumes the pairing code, creates a `betterrdp` peer record and
   stores the identity key and its SHA-256 fingerprint.
3. The host displays the device id and fingerprint. The HostApp writes
   `%ProgramData%\BetterRDP\BetterDesk.json`; the service reads it on start and pair
   changes restart the service. The data directory and files are ACL-restricted to
   `SYSTEM` and `Administrators` with inheritance disabled. The identity key is
   protected with machine-scoped DPAPI (`IdentityKeyProtection: "dpapi"`); legacy
   plaintext base64 keys are migrated on first load.

The fingerprint is pinned: the web client only accepts a host handshake signed by
the key whose SHA-256 matches the fingerprint stored for the device. Compare the
fingerprint in the BetterDesk console with the one shown on the host before connecting.

## Agent channel

`GET /ws/betterrdp/agent` (same listener/port as the BetterDesk API) is authenticated
on every upgrade with headers signed by the paired P-256 key:

- `X-BDRDP-Device` — device id
- `X-BDRDP-Timestamp` — RFC 3339 UTC
- `X-BDRDP-Nonce` — random base64 (single use)
- `X-BDRDP-Signature` — base64 DER ECDSA-SHA256 over
  `BDRDP-Agent-v1\n<device_id>\n<timestamp>\n<nonce>`

## Session relay

The server pairs one browser viewer with the paired host and relays opaque frames.

- Viewer/host control messages are JSON text (`welcome`, `session_open`,
  `session_ack`, `session_close`, `ping`/`pong`).
- Binary frames on the agent link are `[handle:4 BE][kind:1][payload]`, where
  `kind` is `0` for a text frame and `1` for a binary frame. The hub adds/strips
  the handle so the browser side sees the original payload unchanged.
- The host enforces `MaxSessions` (1–32, default 4); excess opens receive
  `session_ack` with `error: "session_limit"`. Duplicate handles are ignored.
- Outbound video is bounded; when the queue is full, the oldest non-keyframe packet
  is dropped and keyframes are preserved.

## End-to-end handshake (browser <-> host)

All handshake messages are JSON text relayed through the hub:

1. Browser -> host: `{"type":"hello","version":1,"epk":"<base64 SPKI>","nonce":"<base64 16B>"}`
2. Host -> browser: `{"type":"accept","version":1,"hostKey":"<base64 SPKI>","epk":"<base64 SPKI>","nonce":"<base64 16B>","sig":"<base64 64B P1363>"}`

The host signs `BetterRDP-E2E-v1\n<browser_epk>\n<host_epk>\n<browser_nonce>\n<host_nonce>`
with its P-256 identity key. The browser verifies the signature and that
`SHA-256(hostKey)` equals the pinned fingerprint before sending anything secret.

Keys: ephemeral ECDH P-256, HKDF-SHA256 with salt `browser_nonce || host_nonce`
and info `BetterRDP-E2E-v1 keys`; first 32 bytes are browser->host, next 32 are
host->browser. Every secure frame is:

```
[version:1][type:1][seq:8 BE][AES-256-GCM ciphertext || 16B tag]
```

with a 12-byte nonce `0x00000000 || seq` and the 10-byte header as AAD. Sequence
numbers are strictly increasing per direction; gaps, replays and tag failures are
rejected.

Frame types: `1` control JSON, `2` video, `3` input, `4` clipboard, `5` audio.

## Control messages

- Browser -> host inside type `1`:
  `{"type":"login","username":"...","password":"...","width":1280,"height":720}`
  Sent only after the host signature is verified; never stored or logged.
- Host -> browser inside type `1`:
  `{"type":"status","state":"starting|ready|error","code":"...","message":"..."}`
  `ready` carries the session size; error codes: `invalid_credentials`,
  `account_unavailable`, `engine_not_ready`, `session_limit`, `rdp_unavailable`,
  `rate_limited`, `session_failed`.

`ready` is sent immediately before the first video packet. Error messages shown to
the browser are generic and browser-safe; internal exception details stay in host
logs without credentials.

## Input (type `3`)

JSON UTF-8 frames from the browser:

- Mouse: `{"type":"mouse","action":"move|down|up|wheel","x":..,"y":..,"button":0..4,"buttons":mask,"delta":..,"deltaX":..}`
- Keyboard: `{"type":"key","action":"down|up","code":"KeyA","key":"a","modifiers":..}`

The host maps keys to Set 1 scancodes and releases all held keys/buttons when the
session closes or the browser window loses focus.

## Video packet (type `2`)

```
[packet version:1 = 1][flags:1 (bit0 keyframe)][width:2 BE][height:2 BE]
[codec len:1][codec UTF-8][encoded chunk]
```

Frames are captured from IronRDP, converted to NV12 and encoded to H.264 with Media
Foundation (hardware encoder when available, software low-latency MFT fallback).
Chunks are Annex B; keyframes carry SPS/PPS and the codec string is derived from the
SPS (e.g. `avc1.4d401e`). The browser decodes with WebCodecs `VideoDecoder`.

## Local RDP session

Each session is backed by the native Windows RDP stack: the connector opens a local
RDP connection to `127.0.0.1:<RDP port>` with the supplied Windows credentials through
IronRDP (NLA/CredSSP), so Windows creates a normal RDP session (logon rules, UAC,
secure desktop, disconnect/reconnect semantics).

- Usernames accept `DOMAIN\\user`, `user@domain` (UPN) or a bare local user.
- Optional `AllowedAccounts` restricts which accounts may open sessions; an empty list
  allows any valid Windows account.
- Repeated failed logins are throttled per account (5 failures in 5 minutes lock the
  account out for 1 minute, reported as `rate_limited`).
- Windows error codes are mapped to the safe error codes above (bad credentials,
  locked/disabled/expired accounts, RDP down, etc.).
- Each connection uses a unique RDP `ClientName` (`BRDP` + 6 hex device hash + 5 hex
  random, 15 chars). When the viewer closes or disconnects, the host disconnects that
  Windows session with `WTSDisconnectSession`, so reconnect can resume the same Windows
  session during the grace period.
- Connector/session start sweeps leftover sessions whose `ClientName` carries this
  device prefix and disconnects them.
- The connector service runs a cleanup loop independently of the WebSocket and the
  HostApp window. Every minute it logs off (`WTSLogoffSession`, standard non-forced
  logoff) RDP sessions generated by this connector whose `ClientName` matches the
  `BRDP` + 11 hex format and that have been disconnected for at least 30 minutes.
  Reconnecting before the deadline changes the session back to active and cancels the
  logoff. Console sessions and ordinary `mstsc` sessions are never touched. Because the
  disconnect time comes from Windows session information, the rule also works after a
  service restart or when the host was unpaired from BetterDesk.
- Banning or deleting the device on the BetterDesk server closes the active agent and
  viewer channels, which disconnects the Windows session and starts the same 30-minute
  cleanup deadline.
- The local console screen is **not** locked or blocked; a local user can keep working
  while remote viewers connect. Closing a viewer only disconnects the RDP session; an
  unsaved Windows session is logged off after the 30-minute grace period.

Passwords exist only in memory inside the E2E channel and the active RDP handshake;
they are never logged or persisted by BetterRDP. BetterDesk can optionally save the
Windows user name and password in the per-account BetterDesk vault when the operator
ticks **Save Windows user name and password in my BetterDesk vault**; that saved copy
is server-decryptable and is documented in BetterDesk `docs/architecture/BETTERRDP.md`.
