<#
.SYNOPSIS
    Decodes a Path of Building 2 (PoB2) share code or XML file into a ForbiddenRitesBot BuildProfile JSON.
.DESCRIPTION
    Supports:
      - Raw PoB2 Base64+zlib share codes (-PobCode)
      - Local PoB2 XML files (-XmlPath)
    Extracts class, ascendancy, target uniques, preferred weapon classes, and keystones (including Chaos Inoculation)
    to emit a stage-ready JSON profile under BuildProfiles\.
#>
[CmdletBinding()]
param(
    [string]$PobCode,
    [string]$XmlPath,
    [string]$ProfileName = "Custom_PoB2_Build",
    [string]$OutDir = "BuildProfiles"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

function Decode-Pob2Code {
    param([string]$Code)
    $clean = $Code.Trim().Replace('-', '+').Replace('_', '/')
    $mod = $clean.Length % 4
    if ($mod -gt 0) { $clean = $clean.PadRight($clean.Length + (4 - $mod), '=') }
    $bytes = [Convert]::FromBase64String($clean)

    # PoB2 uses zlib (2-byte RFC 1950 header + deflate stream)
    $ms = New-Object System.IO.MemoryStream(,$bytes)
    if ($bytes.Length -gt 2 -and $bytes[0] -eq 0x78) {
        $ms.Position = 2
    }
    $ds = New-Object System.IO.Compression.DeflateStream($ms, [System.IO.Compression.CompressionMode]::Decompress)
    $sr = New-Object System.IO.StreamReader($ds, [System.Text.Encoding]::UTF8)
    $xmlText = $sr.ReadToEnd()
    $sr.Close()
    $ds.Close()
    $ms.Close()
    return $xmlText
}

if ([string]::IsNullOrWhiteSpace($PobCode) -and [string]::IsNullOrWhiteSpace($XmlPath)) {
    throw "Provide either -PobCode or -XmlPath."
}

$xmlText = if (-not [string]::IsNullOrWhiteSpace($XmlPath)) {
    Get-Content -Raw -Path $XmlPath -Encoding UTF8
} else {
    Decode-Pob2Code -Code $PobCode
}

[xml]$doc = $xmlText
$buildNode = $doc.SelectSingleNode("//PathOfBuilding2/Build")
if (-not $buildNode) { $buildNode = $doc.SelectSingleNode("//PathOfBuilding/Build") }

$className = if ($buildNode -and $buildNode.GetAttribute("className")) { $buildNode.GetAttribute("className") } else { "Witch" }
$ascName = if ($buildNode -and $buildNode.GetAttribute("ascendClassName")) { $buildNode.GetAttribute("ascendClassName") } else { "Lich" }
$levelStr = if ($buildNode -and $buildNode.GetAttribute("level")) { $buildNode.GetAttribute("level") } else { "90" }

$uniques = New-Object System.Collections.Generic.HashSet[string]([StringComparer]::OrdinalIgnoreCase)
foreach ($itemNode in $doc.SelectNodes("//Items/Item")) {
    $raw = $itemNode.InnerText
    if ($raw -match "Rarity:\s*UNIQUE\s*\r?\n([^\r\n]+)") {
        [void]$uniques.Add($Matches[1].Trim())
    }
}

$hasCI = $false
foreach ($specNode in $doc.SelectNodes("//Tree/Spec")) {
    $nodesAttr = $specNode.GetAttribute("nodes")
    if ($nodesAttr -and $nodesAttr -match "\b54447\b") { $hasCI = $true }
}

$isMinion = ($xmlText -match "Minion|Spectre|Skeletal|Raging Spirits")
$isAttack = ($xmlText -match "Ice Shot|Twister|Whirling|Lightning Arrow|Quarterstaff|Bow|Crossbow")

$weights = if ($isAttack) {
    @{
        "AttackDamage" = 2.4; "PhysicalDamage" = 2.6; "ColdDamage" = 2.2; "LightningDamage" = 2.2
        "AttackSpeed" = 2.8; "CriticalStrikeChance" = 2.4; "CriticalMultiplier" = 2.2; "Projectile" = 35.0
        "MovementVelocity" = 4.0; "Evasion" = 1.8; "EnergyShield" = 1.6; "Life" = 2.0
        "FireResist" = 2.6; "ColdResist" = 2.6; "LightningResist" = 2.6; "AllResist" = 7.0
    }
} elseif ($isMinion) {
    @{
        "MinionSkill" = 65.0; "GemLevel" = 55.0; "AlliesInPresenceDamage" = 3.0; "Minion" = 2.4
        "Spirit" = 6.0; "MovementVelocity" = 3.5; "EnergyShield" = 2.8
        "Life" = $(if ($hasCI) { 0.0 } else { 1.6 })
        "FireResist" = 2.6; "ColdResist" = 2.6; "LightningResist" = 2.6; "AllResist" = 7.0
        "ChaosResist" = $(if ($hasCI) { 0.0 } else { 2.0 })
    }
} else {
    @{
        "AllSpell" = 60.0; "ChaosSpell" = 65.0; "GemLevel" = 60.0; "SpellDamage" = 2.2
        "DamageOverTime" = 3.0; "CastSpeed" = 2.4; "Spirit" = 4.0; "MovementVelocity" = 3.8
        "EnergyShield" = 2.8; "Life" = $(if ($hasCI) { 0.0 } else { 1.6 })
        "FireResist" = 2.6; "ColdResist" = 2.6; "LightningResist" = 2.6; "AllResist" = 7.0
        "ChaosResist" = $(if ($hasCI) { 0.0 } else { 2.0 })
    }
}

$profile = [ordered]@{
    ProfileName = $ProfileName
    Class = $className
    Ascendancy = $ascName
    Description = "Exported from PathOfBuilding-PoE2 (Level $levelStr, CI=$hasCI)"
    Stages = @(
        [ordered]@{
            StageName = "Endgame"
            MinLevel = 1
            MaxLevel = 100
            RequiresChaosInoculation = $hasCI
            TargetMinEnergyShieldForCI = $(if ($hasCI) { 5500 } else { 0 })
            TargetUniques = @($uniques)
            PreferredWeaponClasses = $(if ($isAttack) { @("Bow", "Quiver", "Spear", "Quarterstaff") } elseif ($isMinion) { @("Sceptre", "Focus") } else { @("Wand", "Focus", "Sceptre") })
            PreferredArmourDefense = $(if ($isAttack) { "Evasion" } else { "EnergyShield" })
            StatWeights = $weights
        }
    )
}

if (-not (Test-Path $OutDir)) { New-Item -ItemType Directory -Path $OutDir | Out-Null }
$outPath = Join-Path $OutDir "$ProfileName.json"
$profile | ConvertTo-Json -Depth 6 | Set-Content -Path $outPath -Encoding UTF8
Write-Host "Exported PoB2 BuildProfile -> $outPath (Class=$className, Ascendancy=$ascName, Uniques=$($uniques.Count))"
