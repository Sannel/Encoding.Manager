# Sannel Encoding Runner — polls the server for encode jobs and runs HandBrakeCLI.
#
# Build from the repository root (podman or docker):
#   podman build -f src/Sannel.Encoding.Runner/Dockerfile -t holtsoftware/encode-manager-runner .
# or: pwsh scripts/container/build.ps1 -Target runner   (amd64 + arm64)

ARG HANDBRAKE_VERSION=1.11.2
ARG HANDBRAKE_SHA256=12b046350f2422dc28783ff94229aff4ba5fe5e683431e057355d36163b2593a

# ---------------------------------------------------------------------------------------------------------------------
# HandBrakeCLI, compiled from a pinned source release (for each target platform: amd64 and arm64). Keep this stage
# identical to the one in
# src/Sannel.Encoding.Manager.Web/Dockerfile so both images share the cached layers (HandBrake is only built once).
# Same Ubuntu release as the .NET 11 base images (26.04) so the shared libraries match.
# ---------------------------------------------------------------------------------------------------------------------
FROM docker.io/library/ubuntu:26.04 AS handbrake
ARG HANDBRAKE_VERSION
ARG HANDBRAKE_SHA256
ARG DEBIAN_FRONTEND=noninteractive

RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        autoconf automake build-essential ca-certificates cmake curl git libass-dev libbz2-dev libfontconfig-dev \
        libfreetype-dev libfribidi-dev libharfbuzz-dev libjansson-dev liblzma-dev libmp3lame-dev libnuma-dev \
        libogg-dev libopus-dev libsamplerate0-dev libspeex-dev libssl-dev libtheora-dev libtool libtool-bin \
        libturbojpeg0-dev libvorbis-dev libvpx-dev libx264-dev libxml2-dev m4 make meson nasm ninja-build patch \
        pkg-config python3 tar xz-utils zlib1g-dev \
    && rm -rf /var/lib/apt/lists/*

WORKDIR /build
RUN curl -fsSL -o handbrake.tar.bz2 \
        "https://github.com/HandBrake/HandBrake/releases/download/${HANDBRAKE_VERSION}/HandBrake-${HANDBRAKE_VERSION}-source.tar.bz2" \
    && echo "${HANDBRAKE_SHA256}  handbrake.tar.bz2" | sha256sum -c - \
    && tar -xjf handbrake.tar.bz2 --strip-components=1 \
    && rm handbrake.tar.bz2

# CLI only; no hardware encoders (scans and software encodes need none, and they would add driver dependencies).
RUN ./configure --disable-gtk --disable-qsv --disable-nvenc --disable-nvdec --disable-vce \
        --launch-jobs="$(nproc)" --launch \
    && install -D -m 0755 build/HandBrakeCLI /out/HandBrakeCLI \
    && rm -rf build

# The runtime packages HandBrakeCLI links against, for the final stage to install.
RUN ldd /out/HandBrakeCLI | awk '/=> \// { print $3 }' | xargs -r readlink -f \
        | xargs -r dpkg -S 2>/dev/null | cut -d: -f1 | sort -u > /out/runtime-packages.txt \
    && cat /out/runtime-packages.txt

# ---------------------------------------------------------------------------------------------------------------------
# .NET build
# ---------------------------------------------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /src

# Copy solution, shared build settings (SDK pin, target framework, central package versions) and project files for restore
COPY Sannel.Encoding.Manager.slnx global.json Directory.Build.props Directory.Packages.props ./
COPY src/Sannel.Encoding.Runner/Sannel.Encoding.Runner.csproj src/Sannel.Encoding.Runner/
COPY src/Sannel.Encoding.Manager.HandBrake/Sannel.Encoding.Manager.HandBrake.csproj src/Sannel.Encoding.Manager.HandBrake/

RUN dotnet restore src/Sannel.Encoding.Runner/Sannel.Encoding.Runner.csproj

# Copy everything and publish
COPY src/ src/
RUN dotnet publish src/Sannel.Encoding.Runner/Sannel.Encoding.Runner.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish

# ---------------------------------------------------------------------------------------------------------------------
# Runtime
# ---------------------------------------------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/runtime:11.0 AS final
ARG HANDBRAKE_VERSION
ARG DEBIAN_FRONTEND=noninteractive

COPY --from=handbrake /out/runtime-packages.txt /tmp/handbrake-runtime-packages.txt

# HandBrakeCLI's shared libraries (from the handbrake stage's ldd), plus fonts for burned-in subtitles.
RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        $(cat /tmp/handbrake-runtime-packages.txt) \
        ca-certificates fontconfig fonts-dejavu-core \
    && rm -rf /var/lib/apt/lists/* /tmp/handbrake-runtime-packages.txt

COPY --from=handbrake /out/HandBrakeCLI /usr/local/bin/HandBrakeCLI

# Fail the build early when HandBrakeCLI cannot run.
RUN HandBrakeCLI --version

# HandBrake version the image was built with (read by scripts/container/build.* to decide whether to rebuild).
LABEL org.sannel.handbrake.version="${HANDBRAKE_VERSION}"

# - /app/config: config/appsettings.json overlay (written by `configure`) and its key ring (config/keys/).
# - /app/work:   temporary encode files (downloads, in-progress outputs) — can be large; put it on a big disk.
# Media roots are mounted by the user, e.g. -v /mnt/g:/mnt/g with Filesystem__Roots__0__Label=G and
# Filesystem__Roots__0__Path=/mnt/g (labels must match the server's).
# Everything the runner writes goes under /app/work or /app/config, so it also works as a non-root user
# (e.g. rootless podman with userns_mode: keep-id); /app itself belongs to root.
ENV HandBrake__ExecutablePath=/usr/local/bin/HandBrakeCLI \
    HandBrake__ScanOutputPath=/app/work/handbrake-scans \
    TMPDIR=/app/work

WORKDIR /app
RUN mkdir -p /app/work /app/config
VOLUME ["/app/work"]

COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "Sannel.Encoding.Runner.dll"]
