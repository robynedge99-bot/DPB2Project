<#
.SYNOPSIS
    Audits the Path of Exile 2 / DreamPoeBot2 external ecosystem, checks upstream GitHub repositories for new commits/releases, and validates DreamPoeBot.exe CLI launch strings against the 27 official arguments.
#>
[CmdletBinding()]
param(
    [switch]$CheckUpstreamRepos,
    [string]$ValidateCli,
    [switch]$AuditKnowledgebaseUrls,
    [string]$KnowledgebasePath = ""
)

$ErrorActionPreference = "Stop"
if ([string]::IsNullOrWhiteSpace($KnowledgebasePath)) {
    $ScriptRepoRoot = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $PSScriptRoot)))
    $KnowledgebasePath = Join-Path $ScriptRepoRoot "knowledgebase\04-dpb2-poe2-tools-and-ecosystem.md"
}

# Complete 27 official CLI arguments from Help/CommandLineArguments.txt
$ValidCliSpecs = @{
    "log_path"                = @{ RequiresValue = $true;  Description = "Custom log subdirectory under Logs/" }
    "global_override"         = @{ RequiresValue = $true;  Description = "Alternate GlobalSettings JSON file for multi-client isolation" }
    "pid"                     = @{ RequiresValue = $true;  Description = "Target Path of Exile 2 Process ID (integer)" }
    "pname"                   = @{ RequiresValue = $true;  Description = "Target Path of Exile 2 executable name" }
    "gamesetting"             = @{ RequiresValue = $true;  Description = "Directory containing poe2_production_Config.ini" }
    "noautoattach"            = @{ RequiresValue = $false; Description = "Disable automatic process scanning on launch" }
    "bot"                     = @{ RequiresValue = $true;  Description = "Select active IBot extension by name" }
    "routine"                 = @{ RequiresValue = $true;  Description = "Select active IRoutine combat extension by name" }
    "mover"                   = @{ RequiresValue = $true;  Description = "Select active IPlayerMover extension by name" }
    "silent"                  = @{ RequiresValue = $false; Description = "Suppress modal GUI confirmation dialogs" }
    "exitoncompileerrors"     = @{ RequiresValue = $false; Description = "Exit with code 7 if Roslyn compilation fails" }
    "exitonloaderrors"        = @{ RequiresValue = $false; Description = "Exit with code 9 if assembly loading fails" }
    "failwitherror"           = @{ RequiresValue = $true;  Description = "Force termination with specified numeric exit code" }
    "autostart"               = @{ RequiresValue = $false; Description = "Automatically start bot loop after initialization" }
    "autominimize"            = @{ RequiresValue = $false; Description = "Minimize DPB2 window to taskbar upon launch" }
    "softwarerendering"       = @{ RequiresValue = $false; Description = "Disable WPF DirectX hardware acceleration (VPS/RDP)" }
    "authkey"                 = @{ RequiresValue = $true;  Description = "Supply DreamAuth licensing key" }
    "autoauthlogin"           = @{ RequiresValue = $false; Description = "Automatically submit credentials to DreamAuth" }
    "config"                  = @{ RequiresValue = $true;  Description = "Load named bot configuration profile" }
    "randomprofile"           = @{ RequiresValue = $false; Description = "Randomly select an existing configuration profile" }
    "nocompile"               = @{ RequiresValue = $false; Description = "Skip Roslyn compilation and reuse cached assemblies" }
    "global_backup_directory" = @{ RequiresValue = $true;  Description = "Restore GlobalSettings.json from backup path" }
    "autoupdate"              = @{ RequiresValue = $false; Description = "Automatically execute DreamUpdate.Apply.exe" }
    "autoupdatenorestart"     = @{ RequiresValue = $false; Description = "Apply staged update and exit without restarting" }
    "noupdate"                = @{ RequiresValue = $false; Description = "Bypass remote updater checks" }
    "HookCompatibility0"      = @{ RequiresValue = $false; Description = "Enable fallback hook compatibility mode" }
    "HookCompatibilityDepth"  = @{ RequiresValue = $true;  Description = "Hook unwinding depth threshold (integer)" }
}

$TrackedGitHubRepos = @(
    @{ Repo = "rushtothesun/DPBMcpEval";          Role = "DPB2 In-Process MCP JSON-RPC Bridge" },
    @{ Repo = "yuridevx/csharp-dll-mcp";          Role = ".NET Assembly Metadata MCP Server" },
    @{ Repo = "Sikaka/POE2Radar";                 Role = "PoE2 Read-Only Direct2D Radar & Offset Probe Suite" },
    @{ Repo = "Gordin/GameHelper2";               Role = "PoE2 Out-of-Process ImGui Overlay" },
    @{ Repo = "jchantrell/exiledb";               Role = "PoE2 GGPK / .datc64 to SQLite Extractor" },
    @{ Repo = "LocalIdentity/poe2-datconverter";  Role = "PoE2 .datc64 / .csd to JSON Converter" },
    @{ Repo = "SnosMe/poe-dat-viewer";            Role = "Schema-Driven .datc64 Table Viewer" },
    @{ Repo = "rajtik76/poe2-toolkit";            Role = "PoE2 Patch Asset & Passive Tree Toolkit" },
    @{ Repo = "firerister-ops/MultiABF-Releases"; Role = "MultiABF PoE2 Sandboxing & Multiboxing Manager" }
)

if ($ValidateCli) {
    Write-Host "=== Validating DreamPoeBot.exe CLI Arguments ===" -ForegroundColor Cyan
    $tokens = [regex]::Matches($ValidateCli, '(?:[^\s"]+|"[^"]*")+') | ForEach-Object { $_.Value }
    $errors = 0
    foreach ($token in $tokens) {
        if ($token -match '^(?:--|-|/)(?<name>[^:=]+)(?:[:=](?<val>.*))?$') {
            $argName = $Matches['name']
            $argVal  = $Matches['val']
            $matchedKey = $ValidCliSpecs.Keys | Where-Object { $_ -ieq $argName } | Select-Object -First 1
            if (-not $matchedKey) {
                Write-Host "[ERROR] Unknown CLI argument: '$argName' in token '$token'" -ForegroundColor Red
                $errors++
                continue
            }
            $spec = $ValidCliSpecs[$matchedKey]
            if ($spec.RequiresValue -and [string]::IsNullOrWhiteSpace($argVal)) {
                Write-Host "[ERROR] Argument '$matchedKey' requires a value (e.g. --${matchedKey}:<value>)." -ForegroundColor Red
                $errors++
            } elseif (-not $spec.RequiresValue -and -not [string]::IsNullOrWhiteSpace($argVal)) {
                Write-Host "[WARN] Switch '$matchedKey' does not expect a value, but '$argVal' was supplied." -ForegroundColor Yellow
            } else {
                Write-Host "[OK] --$matchedKey $(if ($argVal) { "= $argVal" }) ($($spec.Description))" -ForegroundColor Green
            }
        } else {
            Write-Host "[ERROR] Malformed CLI token: '$token' (must start with --, -, or /)" -ForegroundColor Red
            $errors++
        }
    }
    if ($errors -gt 0) {
        Write-Error "CLI validation failed with $errors error(s)."
    } else {
        Write-Host "All CLI tokens are valid against the 27 DreamPoeBot.exe arguments." -ForegroundColor Green
    }
}

if ($CheckUpstreamRepos) {
    Write-Host "`n=== Checking Upstream PoE2 / DPB2 GitHub Repositories ===" -ForegroundColor Cyan
    $headers = @{ "User-Agent" = "DPB2-Studio-Ecosystem-Tracker" }
    $results = foreach ($item in $TrackedGitHubRepos) {
        $apiUrl = "https://api.github.com/repos/$($item.Repo)"
        try {
            $resp = Invoke-RestMethod -Uri $apiUrl -Headers $headers -TimeoutSec 15
            [PSCustomObject]@{
                Repository = $item.Repo
                Role       = $item.Role
                Stars      = $resp.stargazers_count
                PushedAt   = $resp.pushed_at
                Archived   = $resp.archived
                Status     = "ONLINE"
            }
        } catch {
            [PSCustomObject]@{
                Repository = $item.Repo
                Role       = $item.Role
                Stars      = "-"
                PushedAt   = "-"
                Archived   = "-"
                Status     = "ERROR ($($_.Exception.Message))"
            }
        }
    }
    $results | Format-Table -AutoSize
}

if ($AuditKnowledgebaseUrls) {
    Write-Host "`n=== Auditing External URLs in $KnowledgebasePath ===" -ForegroundColor Cyan
    if (-not (Test-Path $KnowledgebasePath)) {
        Write-Error "Knowledgebase file not found: $KnowledgebasePath"
    }
    $content = Get-Content -LiteralPath $KnowledgebasePath -Raw
    $urls = [regex]::Matches($content, 'https?://[^\s\)\]`"<>]+') |
        ForEach-Object { $_.Value.TrimEnd('.', ',', ';') } |
        Where-Object { $_ -notmatch 'localhost' } |
        Select-Object -Unique

    foreach ($url in $urls) {
        try {
            $req = Invoke-WebRequest -Uri $url -Method Head -UseBasicParsing -TimeoutSec 12 -ErrorAction Stop
            Write-Host "[HTTP $($req.StatusCode)] $url" -ForegroundColor Green
        } catch {
            $code = if ($_.Exception.Response) { [int]$_.Exception.Response.StatusCode } else { "ERR" }
            if ($code -in @(403, 405, 429)) {
                Write-Host "[HTTP $code - Protected/Active] $url" -ForegroundColor Yellow
            } else {
                Write-Host "[HTTP $code - Check] $url" -ForegroundColor Red
            }
        }
    }
}
