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

Or use the PowerShell helper script (podman only), which builds the server (`holtsoftware/encode-manager`) and the
runner (`holtsoftware/encode-manager-runner`):

```bash
pwsh scripts/container/build.ps1                          # both images, tagged <project version> and latest
pwsh scripts/container/build.ps1 -Target runner -Push     # -Target all|server|runner, -Tag, -Repository
pwsh scripts/container/build.ps1 -IfHandBrakeUpdated -Push
pwsh scripts/container/build.ps1 -Target runner -RunnerPlatforms linux/amd64   # skip the arm64 build
```

The script looks up the latest HandBrake release on GitHub and compares it with the version in the existing local
image (label `org.sannel.handbrake.version`). When the release is newer, the images are built with it and HandBrake
is recompiled. Otherwise the cached HandBrake build is reused. `-IfHandBrakeUpdated` skips any image that already has
the latest HandBrake, which suits a scheduled job.

| Image | Platforms |
|---|---|
| `encode-manager` (server) | linux/amd64 |
| `encode-manager-runner` | linux/amd64, linux/arm64 |

Each image is a multi-arch manifest list. Building arm64 on an x86 machine runs under QEMU, so install it first
(Ubuntu 26.04: `sudo apt install qemu-user-binfmt`; older releases: `qemu-user-static`). The script stops with that hint
if emulation is missing.

Both Dockerfiles share an identical HandBrake stage, so HandBrake is compiled once per platform for both images. The
first amd64 build compiles HandBrake and its bundled libraries in 15–40 minutes; the first arm64 build under QEMU can
take several hours. Later builds reuse the cached layers.

`pwsh` can be installed as a .NET tool: `dotnet tool install --global PowerShell`. If .NET is installed in your home
directory (`~/.dotnet`), also set `DOTNET_ROOT=$HOME/.dotnet` and add `~/.dotnet/tools` to `PATH`.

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

## Runner image

`holtsoftware/encode-manager-runner` contains the runner and HandBrakeCLI (same build as the server). Create the
runner on the server's **Runner Keys** page first, then store the server URL and key with `configure` (encrypted in
the mounted `/app/config`):

```bash
mkdir -p runner-config
podman run --rm -it -v ./runner-config:/app/config:Z \
  docker.io/holtsoftware/encode-manager-runner:latest configure

podman run -d --name encode-runner \
  -v /mnt/g:/mnt/g -v /mnt/q:/mnt/q \
  -v runner-work:/app/work \
  -v ./runner-config:/app/config:Z \
  -e Filesystem__Roots__0__Label=G -e Filesystem__Roots__0__Path=/mnt/g \
  docker.io/holtsoftware/encode-manager-runner:latest
```

- The runner needs only `Runner:ServiceBaseUrl`, `Runner:ApiKey` and its `Filesystem:Roots`; its name comes from the
  key. See the [runner guide](runner.md#configuration).

- Mount the same media roots, with the same labels, as the server.
- `/app/work` holds temporary encode files (downloads and in-progress outputs). Put it on a disk with plenty of space.
- HandBrake is built without hardware encoders (QSV, NVENC, VCE), so encodes use the CPU.

## Compose example

Two examples run the server image (`docker.io/holtsoftware/encode-manager`) with PostgreSQL:

| Folder | Database |
|---|---|
| `examples/postgres/` | Starts its own `postgres:17` container, with its data in `./postgres-data` |
| `examples/remote-postgres/` | Connects to an existing PostgreSQL server (`DB_HOST`, `DB_PORT`, `DB_SSL_MODE`, …). Create the database and user first; the app creates its tables on startup |

`examples/runner/` runs a runner (`docker.io/holtsoftware/encode-manager-runner`) with the same `/mnt/g` → `/mnt/g`
mounts. Add the runner on the server's Runner Keys page, run `podman compose run --rm runner configure` to store the
server URL and key encrypted in `./config`, then `podman compose up -d`.

Both mount local drives at the same paths inside the container (`/mnt/g` → `/mnt/g`), configure them as media roots,
and keep app data in `./server-data`. They also mount `./config` at `/app/config`. Put an `appsettings.json` there
(start from `config/appsettings.example.json`) and its values override the compose environment variables. You can
also write it with `podman compose run --rm server configure`, which encrypts secrets (`enc:`) using a key ring in
`config/keys/`. The server keeps its own encryption keys in a separate `/app/keys` mount (`./keys`): they protect the
Jellyfin API keys and SFTP passwords stored in the database, and sign-in cookies. **Keep `./keys` mounted, writable by
the container user (e.g. `chown 1000:1000 keys` when the service sets `user: "1000:1000"`), and
back it up**; if it is lost, re-enter each Jellyfin server's API key (and SFTP password) on the Jellyfin
page. `DataProtection__KeyPath` moves these keys to another folder (it must be writable by the container user). To read a value back, run `podman compose run --rm server decrypt AzureAd:ClientSecret`, or
`decrypt --all` to list every encrypted value. The `.gitignore` keeps everything in `config/` except the example out of git. In either folder, copy `.env.example` to `.env`, fill it in, then run
`podman compose up -d`.

## Check the tools

```bash
podman run --rm --entrypoint HandBrakeCLI sannel-encoding-manager:dev --version
podman run --rm --entrypoint ffmpeg sannel-encoding-manager:dev -hide_banner -protocols
```

The build itself fails if HandBrakeCLI, ffmpeg's `bluray` protocol, libdvdnav, libbluray, libvlc, the libbluray BD-J
jar or the JRE are missing.
