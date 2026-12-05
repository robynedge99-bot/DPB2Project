param([int]$MaxWaitSeconds = 900)

$sw = [System.Diagnostics.Stopwatch]::StartNew()
$dpbLogDir = "DPB2_Live/Logs"
Write-Host "Waiting for Bot Start event..."

while ($sw.Elapsed.TotalSeconds -lt $MaxWaitSeconds) {
    $latestLog = Get-ChildItem -Path $dpbLogDir -Filter *.txt -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1
    if ($latestLog) {
        $recentLines = Get-Content -Path $latestLog.FullName -Tail 25 -ErrorAction SilentlyContinue
        foreach ($line in $recentLines) {
            if ($line -match "BotManager - \[Start\]" -or $line -match "ForbiddenRitesBot.*Starting" -or $line -match "\[AutoBindSkillBarTask\]") {
                $timeMatch = [regex]::Match($line, "^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}")
                if ($timeMatch.Success) {
                    $logTime = [DateTime]::ParseExact($timeMatch.Value, "yyyy-MM-dd HH:mm:ss", [System.Globalization.CultureInfo]::InvariantCulture)
                    if ($logTime -gt [DateTime]::Now.AddSeconds(-20)) {
                        Write-Host "BOT_STARTED: $line"
                        exit 0
                    }
                }
            }
        }
    }
    Start-Sleep -Milliseconds 1500
}

Write-Host "TIMEOUT"
exit 1
