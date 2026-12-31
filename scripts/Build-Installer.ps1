[CmdletBinding()]
param(
    [string]$Version = ''
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $repo 'artifacts'
$toolDirectory = Join-Path $artifacts 'installer-tools'
$vpk = Join-Path $toolDirectory 'vpk.exe'
$project = Join-Path $repo 'src/InputHack/InputHack.csproj'
$icon = Join-Path $repo 'src/InputHack/Assets/TabWindow.ico'
$toolVersion = '1.2.161'

# 버전은 한 곳(csproj의 <Version>)에서 정하고, 릴리스 태그가 있으면 그 버전으로 덮어쓴다.
if (!$Version) {
    $projectXml = [xml](Get-Content -LiteralPath $project -Raw)
    $Version = [string]$projectXml.Project.PropertyGroup.Version
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "Version '$Version' must look like 1.2.3."
}

$publish = Join-Path $artifacts "publish/$Version"
$release = Join-Path $artifacts "releases/$Version"

if (!(Test-Path -LiteralPath $vpk)) {
    dotnet tool install vpk --tool-path $toolDirectory --version $toolVersion
    if ($LASTEXITCODE -ne 0) { throw 'Velopack tool installation failed.' }
}

# 어셈블리 버전·파일 버전·정보 버전을 모두 패키지 버전과 같은 값으로 맞춘다.
dotnet publish $project -c Release -r win-x64 --self-contained true `
    -p:Version=$Version -p:AssemblyVersion="$Version.0" -p:FileVersion="$Version.0" -p:InformationalVersion=$Version `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw 'Windows x64 publish failed.' }

$builtDll = Join-Path $publish 'InputHack.dll'
if (!(Test-Path -LiteralPath $builtDll)) { throw "Published assembly was not produced: $builtDll" }
$builtVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($builtDll).FileVersion
if ($builtVersion -ne "$Version.0") {
    throw "Published InputHack.dll version ($builtVersion) does not match $Version.0."
}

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

# 앱이 비교하는 업데이트 피드의 버전이 설치 파일 버전과 같은지 확인한다.
$feedFile = Join-Path $release 'releases.win.json'
if (!(Test-Path -LiteralPath $feedFile)) { throw 'Velopack release feed was not produced.' }
$feed = Get-Content -LiteralPath $feedFile -Raw | ConvertFrom-Json
$feedVersions = @($feed.Assets | ForEach-Object { [string]$_.Version } | Select-Object -Unique)
if ($feedVersions.Count -ne 1 -or $feedVersions[0] -ne $Version) {
    throw "Release feed version ($($feedVersions -join ', ')) does not match $Version."
}

$setup = Get-ChildItem -LiteralPath $release -File -Filter 'TabWindow-*-Setup.exe' | Select-Object -First 1
if (!$setup) { throw 'The Windows setup executable was not produced.' }
$installer = Join-Path $release 'TabWindow-Setup.exe'
Copy-Item -LiteralPath $setup.FullName -Destination $installer -Force
Write-Output $installer
