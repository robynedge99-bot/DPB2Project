param(
    [int]$TargetWidth = 1280,
    [int]$TargetHeight = 720,
    [int]$IntervalSeconds = 30,
    [switch]$Once,
    [switch]$SyncInis
)

$ErrorActionPreference = "Stop"

Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;

public static class Poe2WindowSizer
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);

    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT r);

    [DllImport("user32.dll")]
    public static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool IsZoomed(IntPtr hWnd);

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    public static string EnsureClientSize(IntPtr hWnd, int targetW, int targetH)
    {
        if (hWnd == IntPtr.Zero) return "no-hwnd";
        if (IsIconic(hWnd)) return "minimized";

        RECT wr, cr;
        if (!GetWindowRect(hWnd, out wr) || !GetClientRect(hWnd, out cr))
            return "getrect-failed";

        int curW = cr.Right - cr.Left;
        int curH = cr.Bottom - cr.Top;
        if (curW <= 0 || curH <= 0)
            return "empty-rect";

        if (Math.Abs(curW - targetW) <= 2 && Math.Abs(curH - targetH) <= 2)
            return string.Format("ok {0}x{1}", curW, curH);

        if (IsZoomed(hWnd))
            return string.Format("maximized-skip {0}x{1}", curW, curH);

        int borderW = (wr.Right - wr.Left) - curW;
        int borderH = (wr.Bottom - wr.Top) - curH;
        bool ok = SetWindowPos(hWnd, IntPtr.Zero, wr.Left, wr.Top, targetW + borderW, targetH + borderH, SWP_NOZORDER | SWP_NOACTIVATE);
        return string.Format("fixed {0}x{1} -> {2}x{3} (ok={4})", curW, curH, targetW, targetH, ok);
    }
}
"@

function Sync-MultiAbfInis {
    param([int]$W, [int]$H)
    $root = Join-Path $env:LOCALAPPDATA "MultiABF\data"
    if (-not (Test-Path $root)) { return }

    $inis = Get-ChildItem -Path $root -Recurse -File -Filter "poe2_production_Config.ini" -ErrorAction SilentlyContinue
    foreach ($ini in $inis) {
        $txt = Get-Content -Path $ini.FullName -Raw
        $updated = [regex]::Replace($txt, '(?m)^resolution_width=\d+', "resolution_width=$W")
        $updated = [regex]::Replace($updated, '(?m)^resolution_height=\d+', "resolution_height=$H")
        if ($updated -ne $txt) {
            Set-Content -Path $ini.FullName -Value $updated -NoNewline -Encoding UTF8
            Write-Host "[$(Get-Date -Format 'HH:mm:ss')] INI synced -> ${W}x${H}: $($ini.FullName)"
        }
    }
}

function Invoke-ResolutionCheck {
    param([int]$W, [int]$H)

    # Prefer MultiABF-managed PIDs so we don't accidentally shrink a direct manual 1080p PoE2 client
    $pids = New-Object System.Collections.Generic.HashSet[int]
    $apiScript = Join-Path $PSScriptRoot "Invoke-MultiAbfApi.ps1"
    if (Test-Path $apiScript) {
        try {
            $raw = & $apiScript -Action instances 2>$null
            if ($raw) {
                $parsed = $raw | ConvertFrom-Json
                foreach ($inst in $parsed.value) {
                    if ($inst.state -eq "Running" -and $inst.processId) {
                        [void]$pids.Add([int]$inst.processId)
                    }
                }
            }
        } catch { }
    }

    if ($pids.Count -eq 0) {
        Write-Host "[$(Get-Date -Format 'HH:mm:ss')] No running MultiABF PoE2 instances found."
        return
    }

    foreach ($pidNum in $pids) {
        $proc = Get-Process -Id $pidNum -ErrorAction SilentlyContinue
        if (-not $proc -or $proc.MainWindowHandle -eq [IntPtr]::Zero) {
            Write-Host "[$(Get-Date -Format 'HH:mm:ss')] PID ${pidNum}: waiting for window handle."
            continue
        }
        $res = [Poe2WindowSizer]::EnsureClientSize($proc.MainWindowHandle, $W, $H)
        if ($res -notlike "ok *") {
            Write-Host "[$(Get-Date -Format 'HH:mm:ss')] PID ${pidNum}: $res"
        } elseif ($Once) {
            Write-Host "[$(Get-Date -Format 'HH:mm:ss')] PID ${pidNum}: $res"
        }
    }
}

if ($SyncInis) {
    Sync-MultiAbfInis -W $TargetWidth -H $TargetHeight
}

if ($Once) {
    Invoke-ResolutionCheck -W $TargetWidth -H $TargetHeight
    exit 0
}

Write-Host "[$(Get-Date -Format 'HH:mm:ss')] Watching MultiABF PoE2 clients for ${TargetWidth}x${TargetHeight} every ${IntervalSeconds}s..."
while ($true) {
    try {
        Invoke-ResolutionCheck -W $TargetWidth -H $TargetHeight
    } catch {
        Write-Host "[$(Get-Date -Format 'HH:mm:ss')] Check warning: $($_.Exception.Message)"
    }
    Start-Sleep -Seconds $IntervalSeconds
}
