<#
.SYNOPSIS
Creates the archive of one platform in the folder artifacts.
.DESCRIPTION
Archives for macOS need macOS, because the application has to be signed there. It is an ad-hoc signature without a
certificate. Archives for Linux need Linux or macOS, because Windows does not know executable files.
#>
param(
    [Parameter(Mandatory)]
    [ValidateSet('win-x64', 'win-arm64', 'linux-x64', 'osx-arm64', 'osx-x64')]
    [string] $Runtime
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Invoke-Native([scriptblock] $command) {
    & $command | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Command failed with exit code ${LASTEXITCODE}: $command" }
}

# Windows PowerShell does not know the variables for the operating system.
$onWindows = $env:OS -eq 'Windows_NT'
$onMacOS = -not $onWindows -and (uname) -eq 'Darwin'
$system = $Runtime.Split('-')[0]
if ($system -eq 'osx' -and -not $onMacOS) { throw 'This archive can only be created on macOS.' }
if ($system -eq 'linux' -and $onWindows) { throw 'This archive can only be created on Linux or macOS.' }

$root = Split-Path $PSScriptRoot
$project = Join-Path $root 'src/GitVisualizer.App/GitVisualizer.App.csproj'
$version = (dotnet msbuild $project -getProperty:Version).Trim()
$name = "GitVisualizer-$version-$($Runtime.Replace('win-', 'windows-').Replace('osx-', 'macos-'))"
$artifacts = Join-Path $root 'artifacts'
$folder = Join-Path $artifacts $name
$published = Join-Path $artifacts "$name-files"
foreach ($old in $folder, $published) { if (Test-Path $old) { Remove-Item $old -Recurse -Force } }
$null = New-Item $folder -ItemType Directory -Force

# Trimming is not used because it can remove parts that are only needed in rare cases.
Invoke-Native {
    dotnet publish $project -c Release -r $Runtime --self-contained -o $published `
        -p:PublishSingleFile=true -p:PublishReadyToRun=true
}

# The native libraries bring large symbol files that only their developers need.
Get-ChildItem $published -Filter '*.pdb' | Remove-Item

$licenses = Join-Path $folder 'licenses'
if ($system -eq 'osx') {
    $contents = Join-Path $folder 'GitVisualizer.app/Contents'
    $null = New-Item (Join-Path $contents 'Resources') -ItemType Directory -Force
    Move-Item $published (Join-Path $contents 'MacOS')
    Copy-Item (Join-Path $root 'src/GitVisualizer.App/Assets/icon.icns') (Join-Path $contents 'Resources')
    (Get-Content (Join-Path $PSScriptRoot 'macos/Info.plist') -Raw).Replace('@VERSION@', $version) |
        Set-Content (Join-Path $contents 'Info.plist') -NoNewline
    # Without a signature, Macs with Apple silicon do not start a program at all.
    Invoke-Native { codesign --force --deep --sign - (Join-Path $folder 'GitVisualizer.app') }
    Invoke-Native { codesign --verify --deep --strict (Join-Path $folder 'GitVisualizer.app') }
}
else {
    Get-ChildItem $published | Move-Item -Destination $folder
    Remove-Item $published
}

# The licenses of all included packages require that their text is part of the archive.
Copy-Item (Join-Path $PSScriptRoot 'licenses') $licenses -Recurse
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $folder 'LICENSE.txt')
Copy-Item (Join-Path $PSScriptRoot 'START.txt') $folder
$assets = Get-Content (Join-Path $root 'src/GitVisualizer.App/obj/project.assets.json') -Raw | ConvertFrom-Json
$packageFolder = @($assets.packageFolders.PSObject.Properties)[0].Name
$nativeName = @{ win = 'win32'; osx = 'macos'; linux = 'linux' }[$system]
$packages = @(
    foreach ($library in $assets.targets."net10.0/$Runtime".PSObject.Properties) {
        $parts = $library.Value.PSObject.Properties.Name
        # The packages with native libraries are referenced for all platforms.
        $isForeign = $library.Name -match '\.NativeAssets\.(\w+)/' -and $Matches[1] -ne $nativeName
        if ($library.Value.type -eq 'package' -and -not $isForeign -and ($parts -contains 'runtime' -or $parts -contains 'native')) {
            $library.Name.ToLowerInvariant()
        }
    }
    foreach ($runtimePack in $assets.project.frameworks.'net10.0'.downloadDependencies) {
        if ($runtimePack.name -eq "Microsoft.NETCore.App.Runtime.$Runtime") {
            "$($runtimePack.name)/$($runtimePack.version.Trim('[', ']').Split(',')[0])".ToLowerInvariant()
        }
    }
)
$count = 0
foreach ($package in $packages) {
    $texts = @(Get-ChildItem (Join-Path $packageFolder $package) -File | Where-Object Name -Match '^(license|third-party-notices)')
    foreach ($text in $texts) { Copy-Item $text.FullName (Join-Path $licenses "$($package.Split('/')[0])-$($text.BaseName.ToLowerInvariant()).txt") }
    $count += $texts.Count
}
if ($count -lt 6) { throw 'The licenses of the included packages were not found.' }

$archive = Join-Path $artifacts ($name + $(if ($system -eq 'linux') { '.tar.gz' } else { '.zip' }))
if (Test-Path $archive) { Remove-Item $archive }
switch ($system) {
    'win' { Compress-Archive $folder $archive }
    'osx' { Invoke-Native { ditto -c -k --keepParent $folder $archive } }
    'linux' {
        Invoke-Native { chmod +x (Join-Path $folder 'GitVisualizer') }
        Invoke-Native { tar -czf $archive -C $artifacts $name }
    }
}
Remove-Item $folder -Recurse -Force
"Created $archive with $([math]::Round((Get-Item $archive).Length / 1MB, 1)) MB"
