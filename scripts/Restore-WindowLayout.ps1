param(
    [string]$LayoutPath = (Join-Path $PSScriptRoot "..\config\window-layout.json"),
    [switch]$Capture
)

$ErrorActionPreference = "Stop"

Add-Type -TypeDefinition @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

public static class WindowLayoutHelper
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT { public int Left, Top, Right, Bottom; }

    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);

    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const int SW_RESTORE = 9;

    public static IntPtr FindMainVisibleWindow(uint targetPid)
    {
        IntPtr best = IntPtr.Zero;
        int bestArea = 0;
        EnumWindows((h, _) => {
            if (!IsWindowVisible(h)) return true;
            uint pid;
            GetWindowThreadProcessId(h, out pid);
            if (pid != targetPid) return true;
            RECT r;
            if (!GetWindowRect(h, out r)) return true;
            int w = r.Right - r.Left;
            int ht = r.Bottom - r.Top;
            if (w < 100 || ht < 100) return true;
            int area = w * ht;
            if (area > bestArea) { bestArea = area; best = h; }
            return true;
        }, IntPtr.Zero);
        return best;
    }

    public static bool ApplyRect(uint pid, int x, int y, int w, int h)
    {
        IntPtr hwnd = FindMainVisibleWindow(pid);
        if (hwnd == IntPtr.Zero) return false;
        if (IsIconic(hwnd)) ShowWindow(hwnd, SW_RESTORE);
        return SetWindowPos(hwnd, IntPtr.Zero, x, y, w, h, SWP_NOZORDER | SWP_NOACTIVATE);
    }
}
"@

$layout = Get-Content -Path $LayoutPath -Raw | ConvertFrom-Json
$dpbProcs = Get-CimInstance Win32_Process -Filter "Name='DreamPoeBot.exe'" -ErrorAction SilentlyContinue

foreach ($slotName in @("slot-1", "trademule")) {
    $cfg = $layout.slots.$slotName
    if (-not $cfg) { continue }

    $dpb = $dpbProcs | Where-Object { $_.CommandLine -match "slots\\$slotName\\dpb" } | Select-Object -First 1
    if (-not $dpb) {
        Write-Host "[SKIP] $slotName DPB2 not running"
        continue
    }

    $okDpb = [WindowLayoutHelper]::ApplyRect([uint32]$dpb.ProcessId, $cfg.dpb2.x, $cfg.dpb2.y, $cfg.dpb2.width, $cfg.dpb2.height)
    Write-Host "[DPB2] $slotName (PID $($dpb.ProcessId)) -> ($($cfg.dpb2.x), $($cfg.dpb2.y), $($cfg.dpb2.width)x$($cfg.dpb2.height)) ok=$okDpb"

    if ($dpb.CommandLine -match '--pid:(\d+)') {
        $poePid = [uint32]$Matches[1]
        $okPoe = [WindowLayoutHelper]::ApplyRect($poePid, $cfg.poe2.x, $cfg.poe2.y, $cfg.poe2.width, $cfg.poe2.height)
        Write-Host "[PoE2] $slotName (PID $poePid) -> ($($cfg.poe2.x), $($cfg.poe2.y), $($cfg.poe2.width)x$($cfg.poe2.height)) ok=$okPoe"
    }
}
