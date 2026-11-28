# Runner Installation

This guide covers installing the **Encoding Manager Runner** — the background worker service that claims encoding jobs from the server and processes them using HandBrake.

## Supported Platforms

| Platform | Architecture | Method |
|---|---|---|
| Windows | x64, ARM64 | Install script or Docker |
| Linux | x64, ARM64 | Install script or Docker |

---

## Configuration

Every runner needs a key from the server:

1. On the server, open **Runner Keys** (`/runner-keys`) and click **Add Runner**. Copy the key; it is shown once.
2. Give the runner the server URL and the key. The easiest way is the setup wizard, which stores the key encrypted in
   `config/appsettings.json` next to the runner:

   ```bash
   Sannel.Encoding.Runner configure          # installed runner (Windows or Linux)
   podman compose run --rm runner configure  # container (mount /app/config)
   ```

| Setting | Required | Description |
|---|---|---|
| `Runner:ServiceBaseUrl` | Yes | The server's address, e.g. `https://encode.example.com` (use HTTPS) |
| `Runner:ApiKey` | Yes | The runner's key (`ser_…`) from the Runner Keys page. The key also identifies the runner; its name comes from the server |
| `Filesystem:Roots` | Yes | `[{ "Label": "G", "Path": "/mnt/g" }]` — where this runner reaches each media root. Labels must match the server's |
| `Runner:PollIntervalSeconds` | No | How often an idle runner asks for work (default 60) |
| `HandBrake:ExecutablePath` | No | HandBrakeCLI path (default: auto-detect; the container image sets it) |

The runner talks to the server over HTTPS only, sending the key as `Authorization: Bearer`. It is never put in a URL
and is redacted from the runner's HTTP logs. Prefer `configure` (encrypted) or a podman secret over a plain
environment variable, which anyone who can inspect the container or process can read.

To replace a lost or leaked key, use **Rotate** on the Runner Keys page (the old key stops working immediately) and
run `configure` again on the runner.

---

## Install Script (Windows)

### Prerequisites

- Windows 10/11 or Windows Server 2019+
- PowerShell 5.1+ (built-in) or PowerShell 7+
- Administrator privileges
- [HandBrakeCLI](https://handbrake.fr/downloads2.php) installed and accessible in PATH (or configured via `HandBrake:ExecutablePath`)

### Install / Update

1. Download `runner-win-x64.zip` (or `runner-win-arm64.zip` for ARM devices) from the [Releases](https://github.com/Sannel/Encoding.Manager/releases) page.
2. Extract the archive.
3. Open PowerShell **as Administrator** and run:

```powershell
.\install.ps1
```

You will be prompted for an install directory. Press **Enter** to accept the default:

```
C:\Program Files\Encoding Manager\Runner
```

The script will:
- Copy files to the install directory
- Register and start a Windows Service named `sannel-encoding-runner`

If the service is **already installed**, the script automatically stops it, copies the updated files, and restarts it.

### Uninstall

From the install directory, run as Administrator:

```powershell
.\uninstall.ps1
```

This stops the service, removes it, and (after confirmation) deletes the install directory.

---

## Install Script (Linux)

### Prerequisites

- A systemd-based Linux distribution (Ubuntu 20.04+, Debian 11+, RHEL 8+, etc.)
- Root access (`sudo`)
- [HandBrakeCLI](https://handbrake.fr/docs/en/latest/get-handbrake/download-and-install.html) installed (e.g., `sudo apt install handbrake-cli`)

### Install / Update

1. Download `runner-linux-x64.tar.gz` (or `runner-linux-arm64.tar.gz` for ARM devices) from the [Releases](https://github.com/Sannel/Encoding.Manager/releases) page.
2. Extract the archive:

```bash
mkdir -p runner && tar -xzf runner-linux-x64.tar.gz -C runner
```

3. Run the install script:

```bash
sudo ./runner/install.sh
```

You will be prompted for an install directory. Press **Enter** to accept the default:

```
/opt/sannel/encoding-manager/runner
```

The script will:
- Copy files to the install directory
- Create a systemd unit at `/etc/systemd/system/sannel-encoding-runner.service`
- Enable and start the service

If the service is **already installed**, the script automatically stops it, copies the updated files, and restarts it.

### Service Management

```bash
sudo systemctl status sannel-encoding-runner
sudo systemctl stop sannel-encoding-runner
sudo systemctl start sannel-encoding-runner
sudo systemctl restart sannel-encoding-runner
sudo journalctl -u sannel-encoding-runner -f
```

### Uninstall

```bash
sudo ./uninstall.sh
```

This stops and disables the service, removes the systemd unit file, and (after confirmation) deletes the install directory.

---

## Docker

The runner image includes HandBrakeCLI (compiled from source) and is published for `linux/amd64` and `linux/arm64`.

### Image

```
docker.io/holtsoftware/encode-manager-runner:<tag>      # latest, or a version such as 0.0.3
```

### Quick Start

```bash
mkdir -p runner-config
podman run --rm -it -v ./runner-config:/app/config:Z \
  docker.io/holtsoftware/encode-manager-runner:latest configure     # enter the server URL and the runner key

podman run -d --name encode-runner \
  -v /mnt/g:/mnt/g -v /mnt/q:/mnt/q \
  -v ./runner-config:/app/config:Z \
  -v runner-work:/app/work \
  -e Filesystem__Roots__0__Label=G -e Filesystem__Roots__0__Path=/mnt/g \
  -e Filesystem__Roots__1__Label=Q -e Filesystem__Roots__1__Path=/mnt/q \
  docker.io/holtsoftware/encode-manager-runner:latest
```

### Environment Variables

| Variable | Description | Example |
|---|---|---|
| `Runner__ServiceBaseUrl` | The server's address | `https://encode.example.com` |
| `Runner__ApiKey` | Runner key (prefer `configure` / `config/appsettings.json`) | `ser_…` |
| `Runner__PollIntervalSeconds` | How often an idle runner checks for work | `60` |
| `Filesystem__Roots__N__Label` / `__Path` | Media roots (labels match the server's) | `G` / `/mnt/g` |
| `HandBrake__ExecutablePath` | Set by the image | `/usr/local/bin/HandBrakeCLI` |

### Volumes

| Mount Point | Purpose |
|---|---|
| Media roots (e.g. `/mnt/g`) | Source files and encoded output, at the paths in `Filesystem:Roots` |
| `/app/config` | `appsettings.json` written by `configure` (encrypted key) and its key ring (`keys/`) |
| `/app/work` | Temporary encode files (downloads, in-progress outputs) — put it on a disk with plenty of space |

### Docker Compose

See the [Docker Compose](docker-compose.md) guide for a full-stack example with the server, runner, and PostgreSQL.
