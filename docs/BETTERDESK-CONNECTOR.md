# BetterDesk connector (BetterRDP host side)

The connector is an optional Windows service (`BetterRDP.Connector`) that opens an
outbound WebSocket to a BetterDesk server and exposes native Windows RDP sessions
to the BetterDesk web viewer. The host never accepts inbound traffic from BetterDesk.

## Pairing

1. An operator creates a short pairing code in the BetterDesk console
   (`POST /api/pairing/codes`).
2. On the host:

   ```powershell
   BetterRDP.Connector.exe --pair https://betterdesk.example:21114 CODE "Lab PC"
   ```

   The command generates a P-256 identity key (if the host is not paired yet) and
   calls `POST /api/betterrdp/pair` with the device id, name and base64 SPKI public
   key. The server consumes the pairing code, creates a `betterrdp` peer record and
   stores the identity key and its SHA-256 fingerprint.
3. The command prints the device id and fingerprint and writes
   `%ProgramData%\BetterRDP\BetterDesk.json`. The service reads that file on start.

The fingerprint is pinned: the web client only accepts a host handshake signed by
the key whose SHA-256 matches the fingerprint stored for the device.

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
  `session_failed`.

## Video packet (type `2`)

```
[packet version:1 = 1][flags:1 (bit0 keyframe)][width:2 BE][height:2 BE]
[codec len:1][codec UTF-8][encoded chunk]
```

The browser decodes with WebCodecs `VideoDecoder` using the announced codec string.

## Local RDP session

Each session must be backed by the native Windows RDP stack: the connector opens
a local RDP connection to `127.0.0.1:<RDP port>` with the supplied Windows
credentials, so Windows creates a normal RDP session (logon rules, UAC, secure
desktop, disconnect/reconnect semantics). Closing the session disconnects it
(`WTSDisconnectSession`) so the account stays logged in and can be resumed; it is
not a logoff.
