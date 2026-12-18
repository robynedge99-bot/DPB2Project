<#
.SYNOPSIS
    Captures a live PNG screenshot of the Path of Exile 2 window with geometry diagnostics.
.DESCRIPTION
    Uses Win32 PrintWindow (PW_RENDERFULLCONTENT = 2) and falls back to Graphics.CopyFromScreen
    if the captured bitmap appears mostly solid black. Prints HWND, WindowRect, ClientRect,
    ClientOrigin, AspectRatio, and SavedPath.
#>
param(
    [string]$OutputPath = (Join-Path (Split-Path -Parent $PSScriptRoot) "captures\poe2_live.png")
)

$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;
using System.Runtime.InteropServices;

public static class Poe2Win32Capture {
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    public static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("user32.dll")]
    public static extern bool PrintWindow(IntPtr hWnd, IntPtr hdcBlt, uint nFlags);
}
"@

$proc = Get-Process -Name "PathOfExile*" -ErrorAction SilentlyContinue |
    Where-Object { $_.MainWindowHandle -ne [IntPtr]::Zero } |
    Select-Object -First 1

if ($null -eq $proc) {
    throw "No running PathOfExile* window found."
}

$hwnd = $proc.MainWindowHandle
$wRect = New-Object Poe2Win32Capture+RECT
$cRect = New-Object Poe2Win32Capture+RECT
[void][Poe2Win32Capture]::GetWindowRect($hwnd, [ref]$wRect)
[void][Poe2Win32Capture]::GetClientRect($hwnd, [ref]$cRect)
$pt = New-Object Poe2Win32Capture+POINT
$pt.X = 0; $pt.Y = 0
[void][Poe2Win32Capture]::ClientToScreen($hwnd, [ref]$pt)

$winW = $wRect.Right - $wRect.Left
$winH = $wRect.Bottom - $wRect.Top
$cliW = $cRect.Right - $cRect.Left
$cliH = $cRect.Bottom - $cRect.Top
if ($winW -le 0 -or $winH -le 0) {
    throw "Invalid PathOfExile window dimensions: ${winW}x${winH} (window may be minimized)."
}

$parentDir = Split-Path -Parent $OutputPath
if ($parentDir -and -not (Test-Path -LiteralPath $parentDir)) {
    New-Item -ItemType Directory -Path $parentDir -Force | Out-Null
}

function Test-MostlyBlack {
    param([System.Drawing.Bitmap]$Bmp)
    $nonBlack = 0
    $samples = 0
    $stepX = [math]::Max(1, [int]($Bmp.Width / 20))
    $stepY = [math]::Max(1, [int]($Bmp.Height / 15))
    for ($y = [int]($stepY / 2); $y -lt $Bmp.Height; $y += $stepY) {
        for ($x = [int]($stepX / 2); $x -lt $Bmp.Width; $x += $stepX) {
            $c = $Bmp.GetPixel($x, $y)
            $samples++
            if (($c.R + $c.G + $c.B) -gt 24) { $nonBlack++ }
        }
    }
    return ($samples -gt 0 -and ($nonBlack / [double]$samples) -lt 0.05)
}

$bmp = New-Object System.Drawing.Bitmap($winW, $winH)
$g = [System.Drawing.Graphics]::FromImage($bmp)
$hdc = $g.GetHdc()
$pwOk = [Poe2Win32Capture]::PrintWindow($hwnd, $hdc, 2) # PW_RENDERFULLCONTENT
$g.ReleaseHdc($hdc)
$g.Dispose()

$method = "PrintWindow(PW_RENDERFULLCONTENT)"
if (-not $pwOk -or (Test-MostlyBlack -Bmp $bmp)) {
    $bmp.Dispose()
    $bmp = New-Object System.Drawing.Bitmap($winW, $winH)
    $g2 = [System.Drawing.Graphics]::FromImage($bmp)
    $g2.CopyFromScreen($wRect.Left, $wRect.Top, 0, 0, $bmp.Size)
    $g2.Dispose()
    $method = "CopyFromScreen"
}

$bmp.Save($OutputPath, [System.Drawing.Imaging.ImageFormat]::Png)
$isBlack = Test-MostlyBlack -Bmp $bmp
$bmp.Dispose()

$aspect = if ($cliH -gt 0) { [math]::Round($cliW / [double]$cliH, 3) } else { 0 }
Write-Host "HWND=0x$($hwnd.ToString('X')) ($($proc.ProcessName) PID=$($proc.Id))"
Write-Host "WindowRect=($($wRect.Left),$($wRect.Top))..($($wRect.Right),$($wRect.Bottom)) [${winW}x${winH}]"
Write-Host "ClientRect=0,0..$($cRect.Right),$($cRect.Bottom) [${cliW}x${cliH}]"
Write-Host "ClientOrigin=($($pt.X),$($pt.Y))"
Write-Host "AspectRatio=$aspect"
Write-Host "CaptureMethod=$method | MostlyBlack=$isBlack"
Write-Host "SavedPath=$OutputPath"
