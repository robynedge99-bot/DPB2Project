<#
.SYNOPSIS
    Checks https://dreampoebot.com/developers?product=dpb2 for the latest reviewed DPB2
    version, crawls all paginated developer-facing API types, diffs them against the
    local DreamPoeBot.dll metadata bundle, and updates the local catalog and knowledgebase.

.PARAMETER CheckOnly
    Only check the live portal's reviewed DPB2 version and total type count without crawling all pages.

.PARAMETER CrawlNewDetails
    Automatically fetch the full member signatures for any newly detected types not present in the local binary.
#>
param(
    [Parameter(Mandatory = $false)]
    [switch]$CheckOnly,

    [Parameter(Mandatory = $false)]
    [switch]$CrawlNewDetails
)

$ErrorActionPreference = "Stop"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$poe2Root = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
$catalogJsonPath = Join-Path $poe2Root "evidence\dpb2-web-api-catalog-0.4.5.103.json"
$bundlePath = Join-Path $poe2Root "evidence\managed-members-DreamPoeBot-FULL.bundle.json"
$catalogMdPath = Join-Path $poe2Root "knowledgebase\dpb2-web-api-catalog-1052.md"
$midDot = [char]0x00B7

function Clean-HtmlText([string]$html) {
    if ([string]::IsNullOrWhiteSpace($html)) { return "" }
    $text = [regex]::Replace($html, '<[^>]+>', '')
    $text = [System.Net.WebUtility]::HtmlDecode($text)
    return ($text -replace '\s+', ' ').Trim()
}

Write-Host "[PORTAL] Checking https://dreampoebot.com/developers?product=dpb2 ..." -ForegroundColor Cyan
$page1 = (Invoke-WebRequest -Uri "https://dreampoebot.com/developers?q=&product=dpb2&category=&page=1" -UseBasicParsing).Content

$verMatch = [regex]::Match($page1, '<div class="api-versions">(.*?)</div>')
$versionsText = if ($verMatch.Success) { Clean-HtmlText $verMatch.Groups[1].Value } else { "Unknown" }

$countMatch = [regex]::Match($page1, '<span aria-live="polite">(\d+)\s+types found</span>')
$totalTypes = if ($countMatch.Success) { [int]$countMatch.Groups[1].Value } else { 0 }
$totalPages = [Math]::Max(1, [int][Math]::Ceiling(($totalTypes + 12) / 30.0))

Write-Host "[PORTAL] Versions: $versionsText | Total DPB2 Types: $totalTypes (~$totalPages pages)" -ForegroundColor Green

if ($CheckOnly) {
    return
}

$allTypes = New-Object System.Collections.Generic.List[object]
$seenHrefs = New-Object System.Collections.Generic.HashSet[string]

for ($page = 1; $page -le $totalPages; $page++) {
    $html = if ($page -eq 1) { $page1 } else {
        (Invoke-WebRequest -Uri "https://dreampoebot.com/developers?q=&product=dpb2&category=&page=$page" -UseBasicParsing).Content
    }
    $cards = [regex]::Matches($html, '(?s)<article class="api-result">(.*?)</article>')
    foreach ($c in $cards) {
        $body = $c.Groups[1].Value
        $kindMatch = [regex]::Match($body, '<span class="api-kind">(.*?)</span>')
        $h3Match = [regex]::Match($body, '<h3><a href="([^"]+)">(.*?)</a></h3>')
        if (-not $h3Match.Success) { continue }
        $href = $h3Match.Groups[1].Value
        if (-not $seenHrefs.Add($href)) { continue }

        $name = Clean-HtmlText $h3Match.Groups[2].Value
        $kindRaw = Clean-HtmlText $kindMatch.Groups[1].Value
        $kindParts = $kindRaw -split $midDot
        $typeKind = $kindParts[0].Trim()
        $category = if ($kindParts.Count -gt 1) { $kindParts[1].Trim() } else { "Uncategorized" }

        $nsMatch = [regex]::Match($body, '<small class="api-namespace">(.*?)</small>')
        $ns = if ($nsMatch.Success) { Clean-HtmlText $nsMatch.Groups[1].Value } else { "" }

        $pMatch = [regex]::Match($body, '(?s)<p[^>]*>(.*?)</p>')
        $summary = if ($pMatch.Success) { Clean-HtmlText $pMatch.Groups[1].Value } else { "" }

        $statusMatch = [regex]::Match($body, '(?s)<small class="api-result-status"[^>]*>(.*?)</small>')
        $statusNote = if ($statusMatch.Success) { Clean-HtmlText $statusMatch.Groups[1].Value } else { "" }

        $footerMatch = [regex]::Match($body, '<div class="api-result-footer"><span>(\d+)\s+declared member')
        $memberCount = if ($footerMatch.Success) { [int]$footerMatch.Groups[1].Value } else { 0 }

        $allTypes.Add([PSCustomObject]@{
            Name            = $name
            Namespace       = $ns
            Kind            = $typeKind
            Category        = $category
            DeclaredMembers = $memberCount
            Summary         = $summary
            StatusNote      = $statusNote
            Url             = "https://dreampoebot.com$href"
            Slug            = ($href -replace '^/developers/api/dpb2/', '')
            Page            = $page
        })
    }
}

$allTypes | ConvertTo-Json -Depth 5 | Set-Content -Path $catalogJsonPath -Encoding UTF8
Write-Host "[SAVED] Wrote $($allTypes.Count) types to $catalogJsonPath" -ForegroundColor Green

# Diff against local DreamPoeBot.dll metadata bundle
if (Test-Path $bundlePath) {
    $bundle = Get-Content $bundlePath -Raw | ConvertFrom-Json
    $localTypes = $bundle.records[0].normalized_result.types
    $tokenToType = @{}
    foreach ($t in $localTypes) { $tokenToType[[string]$t.token] = $t }

    function Get-NestedShortName($t) {
        $nameClean = [regex]::Replace([string]$t.name, '`\d+', '')
        if ($null -ne $t.enclosing_type_token -and $tokenToType.ContainsKey([string]$t.enclosing_type_token)) {
            return (Get-NestedShortName $tokenToType[[string]$t.enclosing_type_token]) + "." + $nameClean
        }
        return $nameClean
    }

    $localByShortName = @{}
    foreach ($t in $localTypes) {
        $sc = Get-NestedShortName $t
        $localByShortName[$sc] = $true
    }

    $newTypes = @($allTypes | Where-Object {
        $wName = [regex]::Replace($_.Name, '<[^>]+>', '').Trim()
        -not $localByShortName.ContainsKey($wName)
    })

    Write-Host "[DIFF] Types in Web Catalog not in local DreamPoeBot.dll (0.4.5.94): $($newTypes.Count)" -ForegroundColor Yellow
    foreach ($nt in $newTypes) {
        Write-Output "  + [$($nt.Kind) / $($nt.Category)] $($nt.Name) ($($nt.DeclaredMembers) members) -> $($nt.Summary)"
        if ($CrawlNewDetails) {
            $dHtml = (Invoke-WebRequest -Uri $nt.Url -UseBasicParsing).Content
            $mCards = [regex]::Matches($dHtml, '(?s)<pre class="api-signature"[^>]*><code[^>]*>(.*?)</code></pre>')
            foreach ($mc in $mCards) {
                Write-Output "      sig: $(Clean-HtmlText $mc.Groups[1].Value)"
            }
        }
    }
}
