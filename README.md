# Gallium / GalNet

A 2023-compatible Rec Room backend (`Gallium`) plus the restored GalNet website. The
server listens on loopback only; public access is provided by Tailscale Funnel.

## Runtime

- Backend: `http://127.0.0.1:2059` (Kestrel, HTTP/1)
- Public entry: `https://ember.tail298318.ts.net`
- Nameserver JSON: `GET /`
- Website: `/recnet/`, `/recnet/mocha`, `/recnet/developer`, `/privacy`, `/tos`
- Website API: `/recnet/api/status`, `/rooms`, `/users`, `/photos/newest`, `/events`,
  `/announcements`, `/shop`, `/auth/me`. The site is a public, read-only browser;
  website sign-in is intentionally not connected to in-game identity.
- Auth: `/auth/connect/token` (canonical) and `/connect/token` (legacy alias)
- Photon: cloud only. PUN app `e1d0833e-b3ca-449a-9c71-46e3d9a42fd4`, voice app
  `012da42a-ea12-4044-ba1b-ed0575fa0dce`, `PhotonMasterHost=cloud`, port `5058`.
- `GET /photon_access_token` supplies the Photon access token.

## Requirements

- .NET 8 SDK (tested with 8.0.426); project target is `net8.0`, assembly name `Gallium`.
- Tailscale Funnel forwarding to `127.0.0.1:2059`. No VPS, `ply.gg`, or cloudflared.
- The existing `ServerData` and `wwwroot` trees. Do not restore old databases,
  controllers, or 2021 website-only server tooling.
- Cloud Photon must stay enabled; local `photon-server.exe` must remain off. Watchers
  must not restart it.

## Build and run

```powershell
cd C:\Users\dubzy\Documents\GitHub\Ember2023FINALE
dotnet build asdfasdf.csproj -c Release --no-restore
Copy-Item ServerData bin\Release\net8.0\ServerData -Recurse -Force
Start-Process -FilePath bin\Release\net8.0\Gallium.exe -WorkingDirectory .
Get-NetTCPConnection -LocalPort 2059 -State Listen
```

Logs are written to `gallium-server.log` and `gallium-server.log.err`. Stop only the
Gallium process; never stop or restart Rec Room or Photon from automation.

## Layout

- `APIs/` — endpoint groups (auth, rooms, matchmaking, inventions, website, etc.).
- `ServerData/` — accounts, cached accounts, rooms, rooms' metadata, config, logged-in
  tokens, inventions, emoji catalog state, and site metadata.
- `wwwroot/` — static assets, room blobs, and the GalNet frontend under `wwwroot/recnet`.
- `APIs/Inventions.cs` — persistent invention store and client-shaped responses.
- `EmojiCatalog.cs` — watch-menu emoji catalog.
- `*.json`, `*.cs` in the root — seed data and DTOs.
- `*.bak-*` — timestamped backups created before edits.

## Inventions

The 2023 client uploads the invention blob via `POST /upload` (which writes to
`wwwroot/room`) and then calls `POST /api/inventions/v6/save` with the returned
filename. Gallium persists the metadata in `ServerData/Inventions/inventions.json`
(with a `.bak` copy). Every invention response uses readable wire keys only —
the obfuscated member names (`MFCGPPKIGPL`, `ALIAEDKFHHK`, …) are C# identifiers
from the decompile, never JSON keys; emitting them made the client parse fail
(null lists, blank Maker Pen palette):

```json
{
  "Status": 0,
  "Invention": { "InventionId": 5012352472715840658, "Name": "..." },
  "InventionVersion": { "BlobName": "2-....room", "VersionNumber": 1 }
}
```

Save/add-version/update/publish/delete routes require a valid logged-in token and
reject sentinel or no-Meta identities. Read routes cover `v2/mine`, `v2/search`,
`v1/featured`, `v1/details`, `v2/batch`, `v1/versions`, `v1/room`, `v1/tagfilters`,
`v1/dormskinsfromids`, plus recreation aliases.

Spawn and preview need two extra read paths the client builds itself:

- `GET /invention/{blob}.room` (and `/cdn/invention/{blob}.room`) serves the blob
  saved under `wwwroot/room`.
- `GET /api/inventions/v1/personaldetails/{inventionId}` (plus `/v2`, query and
  `v1/get` aliases) returns the readable invention projection with the nested
  `Invention`/`Value` objects, so the details screen
  can render the preview before spawning.

## Rooms and photos

- Room metadata lives in `ServerData/Rooms/<room>/info.json`; blobs live in `wwwroot/room`.
- The RecCenter blob was patched only at field 30 (`ACNKGOGHDHL`, `22` to `20`) so
  2023 clients can load it while keeping `PersistenceVersion = 38` and
  `UgcVersion = 1`. Do not broadly rewrite blobs or set `UgcVersion = 2`.
- `.room` import enforces ownership and accepts newer-build blobs.
- Photos and site metadata are projected read-only through `/recnet/api/*`.

## Quick verification

```powershell
$tok = (Get-Content ServerData\LoggedInUsers.json -Raw | ConvertFrom-Json)[0].token
curl.exe -H "Authorization: $tok" http://127.0.0.1:2059/api/inventions/v2/mine
curl.exe "http://127.0.0.1:2059/api/versioncheck/v4?v=20230405_prod&p=0"
curl.exe http://127.0.0.1:2059/recnet/api/status
curl.exe https://ember.tail298318.ts.net/recnet/
```

`v=20230405_prod&p=0` should return `VersionStatus: 0`. Sentinel identity/nonce
values must be rejected with HTTP 400.

## Guardrails

- Never launch, close, or restart Rec Room; the user performs in-game testing.
- Never start local Photon; cloud Photon only.
- Frontend JavaScript stays same-origin/relative (`/api/...`); no hardcoded frontend host.
- No `global-metadata.dat` patching. The Quest package stays
  `com.ember.dubzydubzicus`; `ns.rec.net`/Photon are forced with runtime native hooks.
- Dev APIs are protected; public website endpoints remain open.
- Preserve accounts, rooms, photos, and inventions; use timestamped backups before edits.
- Maker Pen tooling is out of scope; invention save/read APIs are in scope.

## Notes

- JSON serialization uses `PropertyNamingPolicy = null`, so keys are emitted
  verbatim as written. Invention/wire DTOs use readable names (the obfuscated
  names in the decompile are member identifiers, not JSON keys); `ApiResponse`
  uses lowercase `error`/`success`/`value`.
- Changes are local/uncommitted unless explicitly committed.
