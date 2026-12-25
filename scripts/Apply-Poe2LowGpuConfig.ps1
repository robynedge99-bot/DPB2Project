<#
.SYNOPSIS
    Applies the lowest-GPU [DISPLAY] (and optional [SOUND]) preset to all MultiABF
    Path of Exile 2 poe2_production_Config.ini files.

.DESCRIPTION
    MultiABF overwrites [DISPLAY] in both profiles\ABF_Direct_*\ and
    direct-profiles\<slotIdNoDashes>\ with a minimal 14-line block on slot start,
    stripping keys such as screenspace_effects, light_quality, water_detail,
    upscale, dynamic culling, triple buffering, and bloom so PoE2 refills them
    with high/default values.

    Run this script after MultiABF starts/updates slots (and before launching or
    restarting PoE2 inside a slot) to restore all low-GPU settings while
    preserving [LOGIN], [ACTION_KEYS], [WASD_ACTION_KEYS], and unknown keys.
    Your main personal Documents\My Games\Path of Exile 2 config is NOT touched
    unless -IncludeMainConfig is explicitly passed.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\Apply-Poe2LowGpuConfig.ps1

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File scripts\Apply-Poe2LowGpuConfig.ps1 -ResolutionWidth 1024 -ResolutionHeight 576 -ForegroundFps 20 -BackgroundFps 10 -UpscaleQuality UltraPerformance
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [int]$ResolutionWidth = 1280,
    [int]$ResolutionHeight = 720,
    [int]$ForegroundFps = 30,
    [int]$BackgroundFps = 15,
    [ValidateSet('DLSS', 'FSR', 'XeSS', 'NIS', 'Bilinear')]
    [string]$Upscale = 'DLSS',
    [ValidateSet('UltraPerformance', 'Performance', 'Balanced', 'Quality')]
    [string]$UpscaleQuality = 'Performance',
    [int]$DynamicResFps = 30,
    [double]$BloomStrength = 0.25,
    [ValidateSet('Vulkan', 'DirectX12', 'DirectX11')]
    [string]$Renderer = 'Vulkan',
    [switch]$IncludeMainConfig,
    [switch]$SkipSoundTweaks,
    [switch]$SkipBackup
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Set-IniSections {
    param(
        [Parameter(Mandatory = $true)][AllowEmptyString()][string[]]$Lines,
        [Parameter(Mandatory = $true)][System.Collections.IDictionary]$SectionUpdates
    )

    $result = New-Object System.Collections.Generic.List[string]
    $seenSections = @{}
    $writtenKeys = @{}
    $currentSection = $null

    foreach ($line in $Lines) {
        if ($line -match '^\s*\[([^\]]+)\]\s*$') {
            # Flush any missing keys for the section we are leaving
            if ($null -ne $currentSection -and $SectionUpdates.Contains($currentSection)) {
                $updates = $SectionUpdates[$currentSection]
                $done = $writtenKeys[$currentSection]
                foreach ($k in $updates.Keys) {
                    if (-not $done.ContainsKey($k)) {
                        $result.Add("$k=$($updates[$k])")
                        $done[$k] = $true
                    }
                }
            }

            $currentSection = $matches[1]
            $seenSections[$currentSection] = $true
            if (-not $writtenKeys.ContainsKey($currentSection)) {
                $writtenKeys[$currentSection] = @{}
            }
            $result.Add($line)
            continue
        }

        if ($null -ne $currentSection -and $SectionUpdates.Contains($currentSection) -and $line -match '^\s*([^=;\s]+)\s*=') {
            $key = $matches[1]
            $updates = $SectionUpdates[$currentSection]
            if ($updates.Contains($key)) {
                $result.Add("$key=$($updates[$key])")
                $writtenKeys[$currentSection][$key] = $true
                continue
            }
        }

        $result.Add($line)
    }

    # Flush trailing section
    if ($null -ne $currentSection -and $SectionUpdates.Contains($currentSection)) {
        $updates = $SectionUpdates[$currentSection]
        $done = $writtenKeys[$currentSection]
        foreach ($k in $updates.Keys) {
            if (-not $done.ContainsKey($k)) {
                $result.Add("$k=$($updates[$k])")
                $done[$k] = $true
            }
        }
    }

    # Append any completely missing sections
    foreach ($sectionName in $SectionUpdates.Keys) {
        if (-not $seenSections.ContainsKey($sectionName)) {
            if ($result.Count -gt 0 -and $result[$result.Count - 1] -ne '') {
                $result.Add('')
            }
            $result.Add("[$sectionName]")
            foreach ($k in $SectionUpdates[$sectionName].Keys) {
                $result.Add("$k=$($SectionUpdates[$sectionName][$k])")
            }
        }
    }

    return $result.ToArray()
}

$displayUpdates = [ordered]@{
    'renderer_type'                      = $Renderer
    'device_type'                        = $Renderer
    'fullscreen'                         = 'false'
    'borderless_windowed_fullscreen'     = 'false'
    'maximize_window'                    = 'false'
    'resolution_width'                   = "$ResolutionWidth"
    'resolution_height'                  = "$ResolutionHeight"
    'vsync'                              = 'Off'
    'vsync_mode'                         = 'Off'
    'use_dynamic_resolution'             = 'true'
    'dynamic_resolution_fps'             = "$DynamicResFps"
    'upscale'                            = $Upscale
    'upscale_quality'                    = $UpscaleQuality
    'upscale_resolution'                 = $UpscaleQuality
    'upscale_sharpness'                  = '0'
    'hdr'                                = 'false'
    'texture_quality'                    = 'Low'
    'texture_filtering'                  = '0'
    'screenspace_effects'                = '0'
    'screenspace_effects_resolution'     = '0'
    'global_illumination_detail'         = '0'
    'shadow_type'                        = 'Low'
    'light_quality'                      = '0'
    'water_detail'                       = '0'
    'bloom_strength'                     = "$BloomStrength"
    'reflex_mode'                        = 'Off'
    'framerate_limit_enabled'            = 'true'
    'framerate_limit'                    = "$ForegroundFps"
    'foreground_fps'                     = "$ForegroundFps"
    'background_framerate_limit_enabled' = 'true'
    'background_framerate_limit'         = "$BackgroundFps"
    'background_fps'                     = "$BackgroundFps"
    'triple_buffering'                   = 'false'
    'use_dynamic_particle_culling2'      = 'true'
}

$sectionUpdates = [ordered]@{
    'DISPLAY' = $displayUpdates
}

if (-not $SkipSoundTweaks) {
    $sectionUpdates['SOUND'] = [ordered]@{
        'channel_count'      = 'low'
        'mute_in_background' = 'true'
    }
}

$targets = New-Object System.Collections.Generic.List[string]
$multiAbfRoots = @(
    (Join-Path $env:LOCALAPPDATA 'MultiABF\data\profiles'),
    (Join-Path $env:LOCALAPPDATA 'MultiABF\data\direct-profiles')
)

foreach ($root in $multiAbfRoots) {
    if (Test-Path -LiteralPath $root) {
        Get-ChildItem -LiteralPath $root -Recurse -Filter 'poe2_production_Config.ini' -File -ErrorAction SilentlyContinue |
            Sort-Object FullName |
            ForEach-Object { $targets.Add($_.FullName) }
    }
}

if ($IncludeMainConfig) {
    $mainConfig = Join-Path $env:USERPROFILE 'Documents\My Games\Path of Exile 2\poe2_production_Config.ini'
    if (Test-Path -LiteralPath $mainConfig) {
        $targets.Add($mainConfig)
    }
}

if ($targets.Count -eq 0) {
    Write-Warning 'No poe2_production_Config.ini files found.'
    exit 0
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$updatedCount = 0

foreach ($path in $targets) {
    $item = Get-Item -LiteralPath $path
    if ($item.IsReadOnly) {
        Write-Warning "Skipping read-only file: $path"
        continue
    }

    if ($PSCmdlet.ShouldProcess($path, "Apply PoE2 low-GPU preset (${ResolutionWidth}x${ResolutionHeight}, ${ForegroundFps}/${BackgroundFps} FPS, $Upscale $UpscaleQuality, $Renderer)")) {
        if (-not $SkipBackup) {
            $backupPath = "$path.pre-lowgpu.bak"
            if (-not (Test-Path -LiteralPath $backupPath)) {
                Copy-Item -LiteralPath $path -Destination $backupPath
            }
        }

        $rawLines = [System.IO.File]::ReadAllLines($path, $utf8NoBom)
        $newLines = Set-IniSections -Lines $rawLines -SectionUpdates $sectionUpdates
        [System.IO.File]::WriteAllLines($path, $newLines, $utf8NoBom)
        $updatedCount++
        Write-Output "UPDATED: $path"
    }
}

Write-Output "Done. Updated $updatedCount / $($targets.Count) config file(s)."
Write-Output "Preset: ${ResolutionWidth}x${ResolutionHeight}, $Renderer, ${ForegroundFps}/${BackgroundFps} FPS, $Upscale/$UpscaleQuality, GI/SS/Water/Lights=0, Texture=Low, DynamicCulling=true, TripleBuffer=false, VSync=Off, Reflex=Off"
