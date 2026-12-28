#Requires -Version 7
<#
.SYNOPSIS
  Builds the installer in artifacts\release. It includes .NET, so users do not have to install it.
.PARAMETER SignScript
  A script that signs the file it is given and fails when it cannot. Without it the result is unsigned, for testing only.
#>
param([string] $SignScript, [string] $InnoSetup)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$release = Join-Path $root 'artifacts\release'
$app = Join-Path $release 'app'

if (-not $InnoSetup) {
    $InnoSetup = "$env:LOCALAPPDATA\Programs", ${env:ProgramFiles(x86)}, $env:ProgramFiles |
        ForEach-Object { Join-Path $_ 'Inno Setup 6\ISCC.exe' } | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $InnoSetup) { throw 'Inno Setup 6 was not found. Install it, or pass -InnoSetup.' }
}
$propsXml = [xml](Get-Content -Raw "$root\Directory.Build.props")
$props = $propsXml.SelectSingleNode('/Project/PropertyGroup[Version]')
if (-not $props) { throw 'Could not find a PropertyGroup containing Version in Directory.Build.props.' }

function Find-DotNetRoot {
    $candidates = [System.Collections.Generic.List[string]]::new()
    if ($env:DOTNET_ROOT) { $candidates.Add($env:DOTNET_ROOT) }
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd -and $cmd.Source) { $candidates.Add((Split-Path $cmd.Source)) }
    $info = & dotnet --info 2>$null
    if ($info) {
        foreach ($line in $info) {
            if ($line -match '^\s*Base Path:\s*(.+?)\s*$') {
                $dir = $Matches[1].TrimEnd('\', '/')
                while ($dir) {
                    $candidates.Add($dir)
                    $parent = Split-Path $dir
                    if (-not $parent -or $parent -eq $dir) { break }
                    $dir = $parent
                }
            }
        }
    }
    foreach ($candidate in $candidates | Select-Object -Unique) {
        if ($candidate -and (Test-Path (Join-Path $candidate 'LICENSE.txt')) -and (Test-Path (Join-Path $candidate 'ThirdPartyNotices.txt'))) {
            return $candidate
        }
    }
    throw 'Could not locate .NET LICENSE.txt and ThirdPartyNotices.txt. Set DOTNET_ROOT to the .NET installation directory.'
}

if (Test-Path $release) { Remove-Item $release -Recurse -Force }
dotnet publish "$root\src\HighlightActions.App" -c Release -r win-x64 --self-contained -o $app -v q
if ($LASTEXITCODE) { throw 'Publish failed.' }
$dotnet = Find-DotNetRoot
foreach ($name in 'LICENSE.txt', 'ThirdPartyNotices.txt') { Copy-Item (Join-Path $dotnet $name) "$app\dotnet-$name" }

$arguments = @("/DAppVersion=$($props.Version)", "/DPublisher=$($props.Company)", "/DUrl=$($props.ProjectUrl)", "/DWebsite=$($props.WebsiteUrl)", "/DSourceDir=$app", "/DOutputDir=$release",
    "/DIconFile=$root\src\HighlightActions.App\app.ico", "/DLicenseFile=$root\installer\TERMS.txt", '/Qp')
if ($SignScript) {
    $SignScript = (Resolve-Path $SignScript).Path
    # The .NET files are already signed by Microsoft.
    foreach ($file in "$app\HighlightActions.exe", "$app\HighlightActions.dll", "$app\HighlightActions.Core.dll") {
        pwsh -NoProfile -File $SignScript $file
        if ($LASTEXITCODE -ne 0) { throw "Signing failed for $file (exit code $LASTEXITCODE)." }
    }
    # Inno Setup signs the uninstaller and the installer with this. $q is a quote and $f the file.
    $arguments += '/DSign', ('/Scodesign=pwsh.exe -NoProfile -File $q' + $SignScript + '$q $f')
}
& $InnoSetup @arguments "$root\installer\HighlightActions.iss"
if ($LASTEXITCODE) { throw 'The installer could not be built.' }

$setup = Get-Item "$release\HighlightActions-*-Setup.exe"
"$((Get-FileHash $setup).Hash.ToLower())  $($setup.Name)" | Set-Content "$setup.sha256"
'{0}  {1:N1} MB  {2}' -f $setup.FullName, ($setup.Length / 1MB), ($SignScript ? 'signed' : 'UNSIGNED, for testing only')
