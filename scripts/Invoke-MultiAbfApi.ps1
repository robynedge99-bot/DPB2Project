param(
    [ValidateSet("health", "slots", "instances", "metrics", "launches", "start-profile", "stop-profile", "start-dpb")]
    [string]$Action = "instances",
    [string]$SlotId = $env:MULTIABF_SLOT_ID,
    [string]$ApiBase = "http://127.0.0.1:17841/api/v1",
    [string]$TokenPath = (Join-Path $env:LOCALAPPDATA "MultiABF\data\api.token")
)

$ErrorActionPreference = "Stop"

if ($Action -eq "health") {
    Invoke-RestMethod "$ApiBase/health/live" -TimeoutSec 4 | ConvertTo-Json -Depth 4
    return
}

if (-not (Test-Path -LiteralPath $TokenPath)) {
    throw "MultiABF token file not found at $TokenPath (is MultiABF running?)"
}

$token = (Get-Content -LiteralPath $TokenPath -Raw).Trim()
$headers = @{ "X-MultiClient-Token" = $token }

switch ($Action) {
    "slots"         { Invoke-RestMethod "$ApiBase/slots" -Headers $headers -TimeoutSec 5 | ConvertTo-Json -Depth 5 }
    "instances"     { Invoke-RestMethod "$ApiBase/instances" -Headers $headers -TimeoutSec 5 | ConvertTo-Json -Depth 5 }
    "metrics"       { Invoke-RestMethod "$ApiBase/metrics/current" -Headers $headers -TimeoutSec 5 | ConvertTo-Json -Depth 5 }
    "launches"      { Invoke-RestMethod "$ApiBase/launches" -Headers $headers -TimeoutSec 5 | ConvertTo-Json -Depth 5 }
    "start-profile" { Invoke-RestMethod "$ApiBase/slots/$SlotId/profile/start" -Method Post -Headers $headers -TimeoutSec 120 | ConvertTo-Json -Depth 5 }
    "stop-profile"  { Invoke-RestMethod "$ApiBase/slots/$SlotId/stop" -Method Post -Headers $headers -TimeoutSec 60 | ConvertTo-Json -Depth 5 }
    "start-dpb"     { Invoke-RestMethod "$ApiBase/slots/$SlotId/dpb/start" -Method Post -Headers $headers -TimeoutSec 60 | ConvertTo-Json -Depth 5 }
}
