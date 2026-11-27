#!/usr/bin/env pwsh
<#
.SYNOPSIS
	Builds the Sannel Encoding Manager web image (HandBrakeCLI, disc menu tools, ffmpeg) with podman.

.EXAMPLE
	pwsh scripts/container/build.ps1
	pwsh scripts/container/build.ps1 -Tag ghcr.io/me/encoding-manager-server:dev
.NOTES
	The image is built for linux/amd64 only.
#>
[CmdletBinding()]
param(
	[string]$Tag = 'sannel-encoding-manager:dev',

	# Overrides the pinned HandBrake release; pass -HandBrakeSha256 with it (the source tarball's SHA-256).
	[string]$HandBrakeVersion,

	[string]$HandBrakeSha256,

	# Container engine to use (podman, or docker).
	[string]$Engine = 'podman'
)

$ErrorActionPreference = 'Stop'
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..' '..')

$buildArgs = @('build', '-f', 'src/Sannel.Encoding.Manager.Web/Dockerfile', '--platform', 'linux/amd64', '-t', $Tag)
if ($HandBrakeVersion)
{
	if (-not $HandBrakeSha256)
	{
		throw '-HandBrakeVersion needs -HandBrakeSha256 (the SHA-256 of HandBrake-<version>-source.tar.bz2).'
	}

	$buildArgs += @('--build-arg', "HANDBRAKE_VERSION=$HandBrakeVersion", '--build-arg', "HANDBRAKE_SHA256=$HandBrakeSha256")
}

$buildArgs += '.'

Push-Location $repoRoot
try
{
	Write-Host "$Engine $($buildArgs -join ' ')"
	& $Engine @buildArgs
	if ($LASTEXITCODE -ne 0)
	{
		throw "$Engine build failed with exit code $LASTEXITCODE."
	}
}
finally
{
	Pop-Location
}

Write-Host "Built $Tag. Run it with, for example:"
Write-Host "  $Engine run -d --name encoding-manager -p 8080:8080 -v encoding-data:/app/data -v /srv/rips:/media:ro \"
Write-Host "    -e Filesystem__Roots__0__Label=Rips -e Filesystem__Roots__0__Path=/media $Tag"
