[CmdletBinding()]
param(
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version = '0.1.0'
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $repo 'artifacts'
$toolDirectory = Join-Path $artifacts 'installer-tools'
$vpk = Join-Path $toolDirectory 'vpk.exe'
$publish = Join-Path $artifacts "publish/$Version"
$release = Join-Path $artifacts "releases/$Version"
$project = Join-Path $repo 'src/InputHack/InputHack.csproj'
$icon = Join-Path $repo 'src/InputHack/Assets/TabWindow.ico'
$toolVersion = '1.2.161'

if (!(Test-Path -LiteralPath $vpk)) {
    dotnet tool install vpk --tool-path $toolDirectory --version $toolVersion
    if ($LASTEXITCODE -ne 0) { throw 'Velopack tool installation failed.' }
}

dotnet publish $project -c Release -r win-x64 --self-contained true -p:Version=$Version -o $publish
if ($LASTEXITCODE -ne 0) { throw 'Windows x64 publish failed.' }

$previousRollForward = $env:DOTNET_ROLL_FORWARD
try {
    # vpk can run on the newer runtime installed with this project's SDK.
    $env:DOTNET_ROLL_FORWARD = 'LatestMajor'
    # Construct the display name without a non-ASCII script encoding requirement in Windows PowerShell.
    $displayName = -join ([char[]]@(0xD0ED, 0xC708, 0xB3C4, 0xC6B0))
    $packArguments = @(
        'pack', '--packId', 'TabWindow', '--packTitle', $displayName, '--packVersion', $Version,
        '--packDir', $publish, '--mainExe', 'InputHack.exe', '--runtime', 'win-x64', '--outputDir', $release,
        '--framework', 'webview2', '--shortcuts', 'Desktop,StartMenuRoot'
    )
    if (Test-Path -LiteralPath $icon) { $packArguments += @('--icon', $icon) }
    & $vpk @packArguments
    if ($LASTEXITCODE -ne 0) { throw 'Velopack packaging failed.' }
}
finally {
    $env:DOTNET_ROLL_FORWARD = $previousRollForward
}

$setup = Get-ChildItem -LiteralPath $release -File -Filter 'TabWindow-*-Setup.exe' | Select-Object -First 1
if (!$setup) { throw 'The Windows setup executable was not produced.' }
$installer = Join-Path $release 'TabWindow-Setup.exe'
Copy-Item -LiteralPath $setup.FullName -Destination $installer -Force
Write-Output $installer
