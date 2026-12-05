param(
    [Parameter(Mandatory = $true)][string]$DpbDirectory,
    [string]$DpbAssembly,
    [ValidateSet('All', 'AcademyObserver', 'AcademyBot', 'AcademyRoutine', 'AcademyMover', 'AcademySettings', 'AcademyTasksBot', 'AcademyWorkshop', 'AcademyNearbyAlert')]
    [string]$Project = 'All',
    [ValidateSet('Debug', 'Release')][string]$Configuration = 'Release',
    [string]$Dotnet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
$clientDirectory = (Resolve-Path -LiteralPath $DpbDirectory).Path
$knownProjects = @('AcademyObserver', 'AcademyBot', 'AcademyRoutine', 'AcademyMover', 'AcademySettings', 'AcademyTasksBot', 'AcademyWorkshop', 'AcademyNearbyAlert')
$projects = if ($Project -eq 'All') { @($knownProjects | Where-Object { Test-Path -LiteralPath (Join-Path $PSScriptRoot "$_/$_.csproj") }) } else { @($Project) }
if ($projects.Count -eq 0) { throw 'No Academy projects found. Extract the complete ZIP before building.' }
foreach ($name in $projects) {
    $arguments = @('build', (Join-Path $PSScriptRoot "$name/$name.csproj"), '-c', $Configuration, '--no-incremental',
        "-p:DpbDirectory=$clientDirectory", '-p:UseSharedCompilation=false')
    if ($DpbAssembly) {
        $arguments += "-p:DpbAssembly=$((Resolve-Path -LiteralPath $DpbAssembly).Path)"
    }
    & $Dotnet @arguments
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $name. Fix the first error above; nothing was installed." }
}
Write-Host 'Build complete. Nothing was installed or started.'
Write-Host 'With DPB closed, copy the matching artifacts/Plugins/<name> folder into your DPB Plugins folder.'
