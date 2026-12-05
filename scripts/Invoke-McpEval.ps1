param(
    [string]$Code,
    [string]$CodeFile,
    [string]$Url = "http://localhost:5100/mcp"
)

if (![string]::IsNullOrWhiteSpace($CodeFile)) {
    if (-not (Test-Path $CodeFile)) {
        throw "CodeFile not found: $CodeFile"
    }
    $Code = Get-Content -Raw $CodeFile
}

if ([string]::IsNullOrWhiteSpace($Code)) {
    throw "No code provided. Supply -Code or a valid -CodeFile."
}

# If $Code does not define a class Script, wrap it in class Script { public static object Execute() { ... } }
$wrappedCode = $Code
if ($Code -notmatch "class\s+Script") {
    $wrappedCode = @"
using System;
using System.Collections.Generic;
using System.Linq;
using DreamPoeBot.Loki;
using DreamPoeBot.Loki.Bot;
using DreamPoeBot.Loki.Game;
using DreamPoeBot.Loki.Game.GameData;
using DreamPoeBot.Loki.Game.Objects;

public class Script
{
    public static object Execute()
    {
        $Code
    }
}
"@
}

$payload = @{
    jsonrpc = "2.0"
    id = 1
    method = "tools/call"
    params = @{
        name = "execute"
        arguments = @{
            code = $wrappedCode
        }
    }
} | ConvertTo-Json -Depth 10

try {
    $response = Invoke-RestMethod -Uri $Url -Method Post -ContentType "application/json" -Body $payload
    if ($response.result -and $response.result.content) {
        $response.result.content[0].text
    } else {
        $response | ConvertTo-Json -Depth 10
    }
} catch {
    Write-Error $_
}
