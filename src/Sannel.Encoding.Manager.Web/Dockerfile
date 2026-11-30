# Sannel Encoding Manager web app — with everything needed to scan discs (HandBrakeCLI), map disc menus and take menu
# screenshots (libdvdnav, libbluray + BD-J/Java, libvlc), and detect interlacing (ffmpeg).
#
# Build from the repository root (podman or docker):
#   podman build -f src/Sannel.Encoding.Manager.Web/Dockerfile -t holtsoftware/encode-manager .
# or: pwsh scripts/container/build.ps1 -Target server

ARG HANDBRAKE_VERSION=1.11.2
ARG HANDBRAKE_SHA256=12b046350f2422dc28783ff94229aff4ba5fe5e683431e057355d36163b2593a

# ---------------------------------------------------------------------------------------------------------------------
# HandBrakeCLI, compiled from a pinned source release (distro packages lag behind HandBrake:MinimumVersion).
# Keep this stage identical to the one in src/Sannel.Encoding.Runner/Dockerfile so both images share the cached
# layers (HandBrake is only built once). Same Ubuntu release as the .NET 11 base images (26.04) so the shared libraries
# match.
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
COPY src/Sannel.Encoding.Manager.Web/Sannel.Encoding.Manager.Web.csproj src/Sannel.Encoding.Manager.Web/
COPY src/Sannel.Encoding.Manager.Data/Sannel.Encoding.Manager.Data.csproj src/Sannel.Encoding.Manager.Data/
COPY src/Sannel.Encoding.Manager.HandBrake/Sannel.Encoding.Manager.HandBrake.csproj src/Sannel.Encoding.Manager.HandBrake/
COPY src/Sannel.Encoding.Manager.Migrations.Sqlite/Sannel.Encoding.Manager.Migrations.Sqlite.csproj src/Sannel.Encoding.Manager.Migrations.Sqlite/
COPY src/Sannel.Encoding.Manager.Migrations.Postgres/Sannel.Encoding.Manager.Migrations.Postgres.csproj src/Sannel.Encoding.Manager.Migrations.Postgres/
COPY src/Sannel.Encoding.Manager.Jellyfin/Sannel.Encoding.Manager.Jellyfin.csproj src/Sannel.Encoding.Manager.Jellyfin/
COPY src/Sannel.Encoding.Manager.DiscMenu/Sannel.Encoding.Manager.DiscMenu.csproj src/Sannel.Encoding.Manager.DiscMenu/
COPY src/Sannel.Encoding.Manager.DiscMenu.Probe/Sannel.Encoding.Manager.DiscMenu.Probe.csproj src/Sannel.Encoding.Manager.DiscMenu.Probe/

RUN dotnet restore src/Sannel.Encoding.Manager.Web/Sannel.Encoding.Manager.Web.csproj

# Copy everything and publish
COPY src/ src/
RUN dotnet publish src/Sannel.Encoding.Manager.Web/Sannel.Encoding.Manager.Web.csproj \
    --configuration Release \
    --no-restore \
    --output /app/publish

# ---------------------------------------------------------------------------------------------------------------------
# Runtime
# ---------------------------------------------------------------------------------------------------------------------
FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
ARG HANDBRAKE_VERSION
ARG DEBIAN_FRONTEND=noninteractive

COPY --from=handbrake /out/runtime-packages.txt /tmp/handbrake-runtime-packages.txt

# - HandBrakeCLI's shared libraries (from the handbrake stage's ldd).
# - Disc menu inspection: libdvdnav (DVD menus), libbluray (Blu-ray menus), libbluray-bdj + a JRE (BD-J / Java menus),
#   libvlc (menu screenshots), fonts for the numbered button annotations.
# - Interlace detection: ffmpeg (Ubuntu's build includes the libbluray "bluray:" protocol) runs the idet filter.
RUN apt-get update \
    && apt-get install -y --no-install-recommends \
        $(cat /tmp/handbrake-runtime-packages.txt) \
        libdvdnav4 libbluray3 libbluray-bdj openjdk-17-jre-headless \
        libvlc5 vlc-plugin-base ffmpeg fontconfig fonts-dejavu-core \
    && rm -rf /var/lib/apt/lists/* /tmp/handbrake-runtime-packages.txt \
    && ln -s "/usr/lib/jvm/java-17-openjdk-$(dpkg --print-architecture)" /usr/lib/jvm/bdj-java

COPY --from=handbrake /out/HandBrakeCLI /usr/local/bin/HandBrakeCLI

# Fail the build early when a tool or library is missing.
RUN HandBrakeCLI --version \
    && ffmpeg -hide_banner -protocols 2>/dev/null | grep -qw bluray \
    && ldconfig -p | grep -q 'libdvdnav.so.4' \
    && ldconfig -p | grep -q 'libbluray.so.3' \
    && ldconfig -p | grep -q 'libvlc.so.5' \
    && ls /usr/share/java/libbluray-j2se-*.jar \
    && /usr/lib/jvm/bdj-java/bin/java -version

# HandBrake version the image was built with (read by scripts/container/build.* to decide whether to rebuild).
LABEL org.sannel.handbrake.version="${HANDBRAKE_VERSION}"

# Everything the app writes goes under /app/data (mount a volume there; the default SQLite database is
# /app/data/encoding.db). /app/keys is its own mount for the Data Protection key ring that encrypts the stored Jellyfin
# credentials; it must be writable by the container user. Media roots are mounted by the user, e.g. -v /srv/rips:/media:ro with
# Filesystem__Roots__0__Label=Rips and Filesystem__Roots__0__Path=/media.
ENV ASPNETCORE_HTTP_PORTS=8080 \
    HandBrake__ExecutablePath=/usr/local/bin/HandBrakeCLI \
    HandBrake__ScanOutputPath=/app/data/handbrake-scans \
    DiscMenu__OutputPath=/app/data/disc-menus \
    DataProtection__KeyPath=/app/keys \
    DiscMenu__JavaHome=/usr/lib/jvm/bdj-java

WORKDIR /app
EXPOSE 8080
VOLUME ["/app/data", "/app/keys"]

COPY --from=build /app/publish .

ENTRYPOINT ["dotnet", "Sannel.Encoding.Manager.Web.dll"]
