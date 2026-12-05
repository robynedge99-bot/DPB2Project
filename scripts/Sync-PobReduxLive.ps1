# Sync-PobReduxLive.ps1 - Syncs live DPB2 character level into local PoB Redux MCP (127.0.0.1:7315)
$ErrorActionPreference = "SilentlyContinue"
$tokenPath = Join-Path $env:APPDATA "dev.pobredux.desktop\mcp-token"
if (-not (Test-Path $tokenPath)) { return }

$evalScript = Join-Path $PSScriptRoot "Invoke-McpEval.ps1"
$tmpCs = Join-Path $env:TEMP "sync_pob_level.cs"
@'
if (!LokiPoe.IsInGame || LokiPoe.Me == null) return "0";
return LokiPoe.Me.Level.ToString();
'@ | Set-Content -Path $tmpCs -Encoding UTF8

$out = powershell -ExecutionPolicy Bypass -File $evalScript -CodeFile $tmpCs 2>$null
if ($out -match 'Result:\s*"(\d+)"') {
    $lvl = [int]$Matches[1]
    if ($lvl -gt 0) {
        python -c "import json,os,urllib.request; tok=open(os.path.join(os.environ['APPDATA'],'dev.pobredux.desktop','mcp-token')).read().strip(); h={'Content-Type':'application/json','Accept':'application/json, text/event-stream','Authorization':'Bearer '+tok}; r=urllib.request.urlopen(urllib.request.Request('http://127.0.0.1:7315/mcp',data=json.dumps({'jsonrpc':'2.0','id':1,'method':'initialize','params':{'protocolVersion':'2025-03-26','capabilities':{},'clientInfo':{'name':'Sync','version':'1.0'}}}).encode(),headers=h),timeout=4); sid=r.headers.get('mcp-session-id'); h['mcp-session-id']=sid; urllib.request.urlopen(urllib.request.Request('http://127.0.0.1:7315/mcp',data=json.dumps({'jsonrpc':'2.0','method':'notifications/initialized'}).encode(),headers=h),timeout=4); urllib.request.urlopen(urllib.request.Request('http://127.0.0.1:7315/mcp',data=json.dumps({'jsonrpc':'2.0','id':2,'method':'tools/call','params':{'name':'set_level','arguments':{'level':$lvl}}}).encode(),headers=h),timeout=4); print('Synced PoB Redux level ->', $lvl)"
    }
}
