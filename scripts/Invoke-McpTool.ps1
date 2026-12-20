param(
    [Parameter(Mandatory = $true)]
    [string]$ToolName,
    [hashtable]$Arguments = @{},
    [string]$Url = "http://localhost:5100/mcp"
)

$payload = @{
    jsonrpc = "2.0"
    id = 1
    method = "tools/call"
    params = @{
        name = $ToolName
        arguments = $Arguments
    }
} | ConvertTo-Json -Depth 10

try {
    $response = Invoke-RestMethod -Uri $Url -Method Post -ContentType "application/json" -Body $payload -TimeoutSec 30
    if ($response.result -and $response.result.content) {
        $response.result.content[0].text
    } else {
        $response | ConvertTo-Json -Depth 10
    }
} catch {
    Write-Error $_
}
