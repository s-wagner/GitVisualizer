<#
.SYNOPSIS
Unpacks an archive, starts the program with a repository and checks that it keeps running.
#>
param([Parameter(Mandatory)] [string] $Archive, [Parameter(Mandatory)] [string] $Repository, [int] $Seconds = 10)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$target = Join-Path ([IO.Path]::GetTempPath()) "gitvisualizer-smoke-$([Guid]::NewGuid().ToString('N'))"
$null = New-Item $target -ItemType Directory
$process = $null
try {
    if ($Archive.EndsWith('.tar.gz')) { tar -xzf $Archive -C $target }
    elseif ($env:OS -eq 'Windows_NT') { Expand-Archive $Archive $target }
    else { ditto -x -k $Archive $target }
    $program = Get-ChildItem $target -Recurse -File | Where-Object { $_.Name -in 'GitVisualizer.exe', 'GitVisualizer' } | Select-Object -First 1
    if ($null -eq $program) { throw 'The archive does not contain the program.' }

    # Neither .NET nor Git may be necessary.
    $path = $env:PATH
    $env:PATH = if ($env:OS -eq 'Windows_NT') { "$env:SystemRoot\System32" } else { '/nothing' }
    $env:DOTNET_ROOT = ''
    try {
        $process = Start-Process $program.FullName -ArgumentList "`"$((Resolve-Path $Repository).Path)`"" -PassThru `
            -RedirectStandardError (Join-Path $target 'errors.txt')
    }
    finally { $env:PATH = $path }
    if ($process.WaitForExit($Seconds * 1000)) {
        Get-Content (Join-Path $target 'errors.txt') | Out-Host
        throw "The program ended with exit code $($process.ExitCode)."
    }
    $process.Refresh()
    if ($env:OS -eq 'Windows_NT' -and $process.MainWindowTitle -notlike '*GitVisualizer*') { throw "Unexpected window '$($process.MainWindowTitle)'." }
    "Running after $Seconds seconds with $([int]($process.WorkingSet64 / 1MB)) MB."
}
finally {
    if ($null -ne $process -and -not $process.HasExited) { $process.Kill(); $process.WaitForExit() }
    Remove-Item $target -Recurse -Force
}
