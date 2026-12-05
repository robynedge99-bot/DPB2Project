param([int]$Lines = 40)
$file = Get-ChildItem -Path "DPB2_Live\Logs\*.txt" | Sort-Object LastWriteTime -Descending | Select-Object -First 1
if ($file) {
    Write-Host "Tailing $($file.FullName):"
    Get-Content -Path $file.FullName -Tail $Lines
} else {
    Write-Host "No log file found."
}
