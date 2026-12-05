Add-Type @'
using System;
using System.Runtime.InteropServices;

public class Win32 {
    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
    [DllImport("user32.dll")]
    public static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")]
    public static extern bool MoveWindow(IntPtr hWnd, int X, int Y, int nWidth, int nHeight, bool bRepaint);
}
'@

$proc = Get-Process -Name "DreamPoeBot" -ErrorAction SilentlyContinue
if ($proc) {
    [Win32]::ShowWindow($proc.MainWindowHandle, 9) # SW_RESTORE
    [Win32]::SetForegroundWindow($proc.MainWindowHandle)
    [Win32]::MoveWindow($proc.MainWindowHandle, 200, 200, 960, 850, $true)
    Write-Host "Restored and brought DreamPoeBot to foreground at (200, 200)."
} else {
    Write-Host "DreamPoeBot process not found."
}
