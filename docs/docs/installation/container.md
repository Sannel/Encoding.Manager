# Container (Podman)

The server image (`src/Sannel.Encoding.Manager.Web/Dockerfile`) contains everything the web app needs to work with
ripped discs:

| Feature | What the image provides |
|---|---|
| Disc scans (`scan_disc`, Scan page) | `HandBrakeCLI`, compiled from a pinned HandBrake source release (`HANDBRAKE_VERSION`, default 1.11.2) |
| Disc menu maps and screenshots (`inspect_disc_menus`) | `libdvdnav` (DVD), `libbluray` + `libbluray-bdj` + OpenJDK 17 (Blu-ray HDMV and BD-J), `libvlc` (screenshots), fonts for the numbered annotations |
| Interlace detection | `ffmpeg` (idet filter) |

All disc work — scans, menu inspections and interlace probes — goes through one queue. Only one disc is worked on at a
time, and its items run one after another. Other discs wait with the status `Queued` (MCP `queuePosition` = discs
ahead).

## Build

From the repository root:

```bash
podman build -f src/Sannel.Encoding.Manager.Web/Dockerfile -t sannel-encoding-manager:dev .
```

Or use the helper script:

```bash
pwsh scripts/container/build.ps1                      # -Tag, -HandBrakeVersion/-HandBrakeSha256
scripts/container/build.sh sannel-encoding-manager:dev   # same thing, without PowerShell
```

The image is built for **linux/amd64 only**; there is no arm64 server image. The first build compiles HandBrake and
its bundled libraries, which takes 15–40 minutes. Later builds reuse that layer.

To use another HandBrake release, pass its version and the SHA-256 of `HandBrake-<version>-source.tar.bz2` (the
digest is listed on the GitHub release):

```bash
podman build -f src/Sannel.Encoding.Manager.Web/Dockerfile \
  --build-arg HANDBRAKE_VERSION=1.11.2 \
  --build-arg HANDBRAKE_SHA256=12b046350f2422dc28783ff94229aff4ba5fe5e683431e057355d36163b2593a \
  -t sannel-encoding-manager:dev .
```

## Run

```bash
podman run -d --name encoding-manager \
  -p 8080:8080 \
  -v encoding-data:/app/data \
  -v /srv/rips:/media:ro,Z \
  -e Filesystem__Roots__0__Label=Rips \
  -e Filesystem__Roots__0__Path=/media \
  -e AzureAd__TenantId=<tenant id> \
  -e AzureAd__ClientId=<client id> \
  -e AzureAd__ClientSecret=<client secret> \
  sannel-encoding-manager:dev
```

- `/app/data` holds the SQLite database (`encoding.db`), the HandBrake scan JSON (`handbrake-scans/`) and the menu
  screenshots (`disc-menus/`). Keep it on a volume.
- Mount rip folders read-only. On SELinux hosts add `:Z` (private) or `:z` (shared) so the container can read them.
- The image sets `HandBrake__ExecutablePath`, `HandBrake__ScanOutputPath`, `DiscMenu__OutputPath` and
  `DiscMenu__JavaHome`. Override them only if you change the image.

## Check the tools

```bash
podman run --rm --entrypoint HandBrakeCLI sannel-encoding-manager:dev --version
podman run --rm --entrypoint ffmpeg sannel-encoding-manager:dev -hide_banner -protocols
```

The build itself fails if HandBrakeCLI, ffmpeg's `bluray` protocol, libdvdnav, libbluray, libvlc, the libbluray BD-J
jar or the JRE are missing.
