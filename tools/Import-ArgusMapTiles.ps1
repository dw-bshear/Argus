<#
.SYNOPSIS
Imports an offline Leaflet raster tile package for Argus.

.DESCRIPTION
Argus application releases intentionally do not include multi-GB map tile sets. Run this post-install task on the IIS server after deploying the Argus application package. The input may be either a .zip file containing zoom folders or an already-extracted directory. Expected layout is {z}\{x}\{y}.png for zoom levels 3 through 8.
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [Parameter(Mandatory = $true)]
    [string]$TilePackage,

    [string]$Destination = "C:\inetpub\Argus\wwwroot\map-tiles",

    [int[]]$RequiredZoomLevels = (3..8),

    [switch]$CleanDestination
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Resolve-FullPath {
    param([Parameter(Mandatory = $true)][string]$Path)
    $executionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
}

function Test-ZoomFolders {
    param(
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][int[]]$ZoomLevels
    )

    $missing = @()
    foreach ($zoom in $ZoomLevels) {
        $zoomPath = Join-Path $Root ([string]$zoom)
        if (-not (Test-Path -LiteralPath $zoomPath -PathType Container)) {
            $missing += $zoom
        }
    }

    return $missing
}

$source = Resolve-FullPath $TilePackage
if (-not (Test-Path -LiteralPath $source)) {
    throw "Tile package '$TilePackage' was not found."
}

$destinationPath = Resolve-FullPath $Destination
$tempRoot = $null
$importRoot = $source

try {
    if ((Get-Item -LiteralPath $source).PSIsContainer) {
        $importRoot = $source
    }
    elseif ([IO.Path]::GetExtension($source).Equals(".zip", [StringComparison]::OrdinalIgnoreCase)) {
        $hash = Get-FileHash -LiteralPath $source -Algorithm SHA256
        Write-Host "Tile package SHA256: $($hash.Hash)"
        $tempRoot = Join-Path ([IO.Path]::GetTempPath()) ("ArgusMapTiles-" + [Guid]::NewGuid().ToString("N"))
        New-Item -ItemType Directory -Path $tempRoot | Out-Null
        Expand-Archive -LiteralPath $source -DestinationPath $tempRoot -Force
        $candidateRoots = @($tempRoot) + @(Get-ChildItem -LiteralPath $tempRoot -Directory | Select-Object -ExpandProperty FullName)
        $importRoot = $candidateRoots | Where-Object { @(Test-ZoomFolders -Root $_ -ZoomLevels $RequiredZoomLevels).Count -eq 0 } | Select-Object -First 1
        if (-not $importRoot) {
            throw "Could not find zoom folders $($RequiredZoomLevels -join ', ') in the extracted tile package."
        }
    }
    else {
        throw "TilePackage must be a .zip file or a directory."
    }

    $missingZoomLevels = @(Test-ZoomFolders -Root $importRoot -ZoomLevels $RequiredZoomLevels)
    if ($missingZoomLevels.Count -gt 0) {
        throw "Tile package is missing required zoom folders: $($missingZoomLevels -join ', '). Expected zoom levels: $($RequiredZoomLevels -join ', ')."
    }

    if ($PSCmdlet.ShouldProcess($destinationPath, "Import Argus offline map tiles")) {
        if ($CleanDestination -and (Test-Path -LiteralPath $destinationPath)) {
            Remove-Item -LiteralPath $destinationPath -Recurse -Force
        }

        New-Item -ItemType Directory -Path $destinationPath -Force | Out-Null
        foreach ($zoom in $RequiredZoomLevels) {
            $sourceZoom = Join-Path $importRoot ([string]$zoom)
            $destinationZoom = Join-Path $destinationPath ([string]$zoom)
            if (Test-Path -LiteralPath $destinationZoom) {
                Remove-Item -LiteralPath $destinationZoom -Recurse -Force
            }
            Copy-Item -LiteralPath $sourceZoom -Destination $destinationPath -Recurse -Force
        }
    }

    $tileCount = (Get-ChildItem -LiteralPath $destinationPath -Recurse -File -Include *.png,*.jpg,*.jpeg,*.webp | Measure-Object).Count
    Write-Host "Imported Argus offline map tiles."
    Write-Host "Destination: $destinationPath"
    Write-Host "Zoom levels: $($RequiredZoomLevels -join ', ')"
    Write-Host "Tile files found: $tileCount"
    Write-Host "Leaflet URL pattern: /map-tiles/{z}/{x}/{y}.png"
}
finally {
    if ($tempRoot -and (Test-Path -LiteralPath $tempRoot)) {
        Remove-Item -LiteralPath $tempRoot -Recurse -Force
    }
}
