#!/usr/bin/env sh
# Builds the Sannel Encoding Manager web image (HandBrakeCLI, disc menu tools, ffmpeg) with podman, for linux/amd64.
# Same as build.ps1 for hosts without PowerShell.
#
#   scripts/container/build.sh [tag]
#   ENGINE=docker scripts/container/build.sh
#   HANDBRAKE_VERSION=1.11.2 HANDBRAKE_SHA256=<sha256 of the source tarball> scripts/container/build.sh
set -eu

TAG="${1:-sannel-encoding-manager:dev}"
ENGINE="${ENGINE:-podman}"
REPO_ROOT="$(cd "$(dirname "$0")/../.." && pwd)"

set -- build -f src/Sannel.Encoding.Manager.Web/Dockerfile --platform linux/amd64 -t "$TAG"
if [ -n "${HANDBRAKE_VERSION:-}" ]; then
	if [ -z "${HANDBRAKE_SHA256:-}" ]; then
		echo "HANDBRAKE_VERSION needs HANDBRAKE_SHA256 (the SHA-256 of HandBrake-<version>-source.tar.bz2)." >&2
		exit 1
	fi
	set -- "$@" --build-arg "HANDBRAKE_VERSION=$HANDBRAKE_VERSION" --build-arg "HANDBRAKE_SHA256=$HANDBRAKE_SHA256"
fi

cd "$REPO_ROOT"
echo "$ENGINE $* ."
"$ENGINE" "$@" .

echo "Built $TAG. Run it with, for example:"
echo "  $ENGINE run -d --name encoding-manager -p 8080:8080 -v encoding-data:/app/data -v /srv/rips:/media:ro \\"
echo "    -e Filesystem__Roots__0__Label=Rips -e Filesystem__Roots__0__Path=/media $TAG"
