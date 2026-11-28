#!/usr/bin/env pwsh
<#
.SYNOPSIS
	Builds the Sannel Encoding Manager container images (server and/or runner) with podman, using the latest
	HandBrake release.

.DESCRIPTION
	Looks up the latest HandBrake release on GitHub and compares it with the HandBrake version recorded in the
	existing local image (label org.sannel.handbrake.version). When the release is newer, the image is built with it
	(HandBrake is recompiled); otherwise the cached HandBrake layers are reused. With -IfHandBrakeUpdated, a target
	whose image already has the latest HandBrake is skipped entirely.

	Images (each a multi-arch manifest list, tagged <Tag> and latest):
	  server: <Repository>/encode-manager         linux/amd64
	  runner: <Repository>/encode-manager-runner  linux/amd64 and linux/arm64

	Building a platform other than the host's (e.g. arm64 on an x86 machine) runs under QEMU emulation, which needs
	QEMU user-mode emulation (Ubuntu 26.04: sudo apt install qemu-user-binfmt; older releases: qemu-user-static)
	and takes a long time the first time, because HandBrake is
	compiled for each platform. Later builds reuse the cached HandBrake layers.

.EXAMPLE
	pwsh scripts/container/build.ps1                           # both images, tagged with the project version
	pwsh scripts/container/build.ps1 -Target runner -Push
	pwsh scripts/container/build.ps1 -IfHandBrakeUpdated -Push  # e.g. from a scheduled job
	pwsh scripts/container/build.ps1 -Target runner -RunnerPlatforms linux/amd64   # skip the slow arm64 build
	pwsh scripts/container/build.ps1 -HandBrakeVersion 1.11.2 -HandBrakeSha256 <sha256>
#>
[CmdletBinding()]
param(
	[ValidateSet('all', 'server', 'runner')]
	[string]$Target = 'all',

	# Image tag. Default: the <Version> in src/Sannel.Encoding.Manager.Web/Sannel.Encoding.Manager.Web.csproj.
	[string]$Tag,

	[string]$Repository = 'docker.io/holtsoftware',

	# Platforms for the server image (comma-separated).
	[string]$ServerPlatforms = 'linux/amd64',

	# Platforms for the runner image (comma-separated).
	[string]$RunnerPlatforms = 'linux/amd64,linux/arm64',

	# Pin a HandBrake release instead of looking up the latest; pass -HandBrakeSha256 with it.
	[string]$HandBrakeVersion,

	[string]$HandBrakeSha256,

	# Only build a target when the latest HandBrake is newer than the one in its existing image.
	[switch]$IfHandBrakeUpdated,

	# Push <Tag> and latest (all platforms) after building.
	[switch]$Push
)

$ErrorActionPreference = 'Stop'
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..' '..')

$targets = [ordered]@{
	server = @{
		Image = "$Repository/encode-manager"
		Dockerfile = 'src/Sannel.Encoding.Manager.Web/Dockerfile'
		Platforms = $ServerPlatforms
	}
	runner = @{
		Image = "$Repository/encode-manager-runner"
		Dockerfile = 'src/Sannel.Encoding.Runner/Dockerfile'
		Platforms = $RunnerPlatforms
	}
}
$selected = if ($Target -eq 'all') { @($targets.Keys) } else { @($Target) }

function Invoke-Podman
{
	Write-Host "podman $($args -join ' ')"
	& podman @args
	if ($LASTEXITCODE -ne 0)
	{
		throw "podman $($args[0]) failed with exit code $LASTEXITCODE."
	}
}

if (-not (Get-Command podman -ErrorAction SilentlyContinue))
{
	throw 'podman is not installed.'
}

if (-not $Tag)
{
	[xml]$project = Get-Content (Join-Path $repoRoot 'src/Sannel.Encoding.Manager.Web/Sannel.Encoding.Manager.Web.csproj')
	$Tag = $project.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1
	if (-not $Tag)
	{
		throw 'No <Version> in the web project; pass -Tag.'
	}
}

# --- Which HandBrake release to build ---------------------------------------------------------------------------------
if ($HandBrakeVersion)
{
	if (-not $HandBrakeSha256)
	{
		throw '-HandBrakeVersion needs -HandBrakeSha256 (the SHA-256 of HandBrake-<version>-source.tar.bz2).'
	}
}
else
{
	try
	{
		$release = Invoke-RestMethod -Uri 'https://api.github.com/repos/HandBrake/HandBrake/releases/latest' -Headers @{ 'User-Agent' = 'container-build-script' }
		$HandBrakeVersion = $release.tag_name
		$asset = $release.assets | Where-Object { $_.name -eq "HandBrake-$HandBrakeVersion-source.tar.bz2" } | Select-Object -First 1
		if (-not $asset -or -not $asset.digest -or -not $asset.digest.StartsWith('sha256:'))
		{
			throw 'the release has no source tarball with a SHA-256 digest'
		}

		$HandBrakeSha256 = $asset.digest.Substring('sha256:'.Length)
		Write-Host "Latest HandBrake release: $HandBrakeVersion"
	}
	catch
	{
		Write-Warning "Could not look up the latest HandBrake release ($($_.Exception.Message)); using the version pinned in the Dockerfiles."
		$HandBrakeVersion = $null
		$HandBrakeSha256 = $null
	}
}

# HandBrake version recorded in an existing local image (or manifest list), or $null.
function Get-ImageHandBrakeVersion([string]$ref)
{
	$value = & podman image inspect --format '{{ index .Config.Labels "org.sannel.handbrake.version" }}' $ref 2>$null
	if ($LASTEXITCODE -ne 0 -or -not $value -or $value -eq '<no value>')
	{
		return $null
	}

	return "$value".Trim()
}

function Test-Newer([string]$candidate, [string]$current)
{
	if (-not $current)
	{
		return $true
	}

	try
	{
		return [version]$candidate -gt [version]$current
	}
	catch
	{
		return $candidate -ne $current
	}
}

# Frees a tag for a new manifest list: removes an old manifest list, or untags a plain image (its layers stay cached).
function Clear-Reference([string]$ref)
{
	& podman manifest exists $ref 2>$null
	if ($LASTEXITCODE -eq 0)
	{
		Invoke-Podman manifest rm $ref | Out-Null
		return
	}

	& podman image exists $ref 2>$null
	if ($LASTEXITCODE -eq 0)
	{
		Invoke-Podman untag $ref $ref
	}
}

# Non-native platforms need QEMU registered with binfmt_misc.
function Assert-Emulation([string]$platforms)
{
	if (-not $IsLinux)
	{
		return
	}

	$hostArch = switch ((uname -m).Trim()) { 'x86_64' { 'amd64' } 'aarch64' { 'arm64' } default { $_ } }
	foreach ($platform in $platforms.Split(',', [StringSplitOptions]::RemoveEmptyEntries))
	{
		$arch = ($platform.Trim() -split '/')[1]
		$qemu = switch ($arch) { 'arm64' { 'qemu-aarch64' } 'amd64' { 'qemu-x86_64' } default { "qemu-$arch" } }
		if ($arch -ne $hostArch -and -not (Test-Path "/proc/sys/fs/binfmt_misc/$qemu"))
		{
			throw "Building $platform on this $hostArch host needs QEMU emulation: sudo apt install qemu-user-binfmt (qemu-user-static on older Ubuntu), or pass -RunnerPlatforms / -ServerPlatforms linux/$hostArch."
		}
	}
}

# --- Build ------------------------------------------------------------------------------------------------------------
Push-Location $repoRoot
try
{
	$built = @()
	foreach ($name in $selected)
	{
		$t = $targets[$name]
		$current = Get-ImageHandBrakeVersion "$($t.Image):latest"
		if ($HandBrakeVersion)
		{
			if (Test-Newer $HandBrakeVersion $current)
			{
				Write-Host "[$name] HandBrake $HandBrakeVersion is newer than the image's ($(if ($current) { $current } else { 'none' })): building with it (compiled unless already cached)."
			}
			elseif ($IfHandBrakeUpdated)
			{
				Write-Host "[$name] Image already has HandBrake $current; skipping (-IfHandBrakeUpdated)."
				continue
			}
			else
			{
				Write-Host "[$name] Image already has HandBrake $current; the cached HandBrake build is reused."
			}
		}

		Assert-Emulation $t.Platforms
		$versioned = "$($t.Image):$Tag"
		$latest = "$($t.Image):latest"
		Clear-Reference $versioned
		Clear-Reference $latest

		$buildArgs = @('build', '-f', $t.Dockerfile, '--platform', $t.Platforms, '--manifest', $versioned)
		if ($HandBrakeVersion)
		{
			$buildArgs += @('--build-arg', "HANDBRAKE_VERSION=$HandBrakeVersion", '--build-arg', "HANDBRAKE_SHA256=$HandBrakeSha256")
		}

		$buildArgs += '.'
		Invoke-Podman @buildArgs
		# Tag the same manifest list (copying it with `manifest create --all` can reference instances that are not
		# stored locally, e.g. the digest of an image previously pushed).
		Invoke-Podman tag $versioned $latest
		$built += $name
	}

	if ($Push)
	{
		foreach ($name in $built)
		{
			$image = $targets[$name].Image
			foreach ($ref in @("${image}:$Tag", "${image}:latest"))
			{
				Invoke-Podman manifest push --all $ref "docker://$ref"
			}
		}
	}
}
finally
{
	Pop-Location
}

if ($built.Count -eq 0)
{
	Write-Host 'Nothing to build.'
}
else
{
	foreach ($name in $built)
	{
		$t = $targets[$name]
		Write-Host "Built $($t.Image):$Tag and :latest for $($t.Platforms)$(if ($Push) { ', pushed' })."
	}
}
