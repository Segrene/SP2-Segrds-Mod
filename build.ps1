[CmdletBinding()]
param(
    [string]$GameRoot = 'C:\Program Files (x86)\Steam\steamapps\common\SimplePlanes 2',
    [string]$LoaderZip,
    [switch]$Install,
    [switch]$TestFlight,
    [switch]$TestApproach
)
if ($TestApproach) { $TestFlight = $true }
$ErrorActionPreference = 'Stop'
$local = Join-Path $PSScriptRoot '_local'
$loader = Join-Path $local 'loader'
$plugins = Join-Path $GameRoot 'BepInEx\plugins'
$exe = Join-Path $GameRoot 'SimplePlanes 2.exe'
if (!(Test-Path -LiteralPath $exe -PathType Leaf) -or !(Test-Path -LiteralPath (Join-Path $GameRoot 'SimplePlanes 2_Data\Managed\Game.dll'))) {
    throw "SP2 Mono installation not found at $GameRoot"
}
New-Item -ItemType Directory -Force -Path $local | Out-Null
$env:DOTNET_CLI_HOME = $local
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_NOLOGO = '1'
if (!(Test-Path -LiteralPath "$loader\BepInEx\core\BepInEx.dll")) {
    if (!$LoaderZip) {
        $LoaderZip = Join-Path $local 'BepInEx_win_x64_5.4.23.5.zip'
        if (!(Test-Path -LiteralPath $LoaderZip)) {
            Invoke-WebRequest -Uri 'https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.5/BepInEx_win_x64_5.4.23.5.zip' -OutFile $LoaderZip
        }
    }
    if ((Get-FileHash -LiteralPath $LoaderZip -Algorithm SHA256).Hash -ne '82f9878551030f54657792c0740d9d51a09500eeae1fba21106b0c441e6732c4') {
        throw 'BepInEx SHA-256 mismatch'
    }
    Expand-Archive -LiteralPath $LoaderZip -DestinationPath $loader
}
dotnet build "$PSScriptRoot\SmokeTest\SP2Smoke.csproj" -c Release -m:1 -p:UseSharedCompilation=false -p:BuildInParallel=false "-p:GameRoot=$GameRoot"
if ($LASTEXITCODE -ne 0) { throw "Build failed ($LASTEXITCODE)" }
$release = Join-Path $PSScriptRoot 'release'
New-Item -ItemType Directory -Force -Path $release | Out-Null
$mods = 'AceCamera','FlightHUD','ViewDistance','WutheringWinds'
foreach ($mod in $mods) {
    Copy-Item -LiteralPath "$PSScriptRoot\$mod\bin\Release\net48\$mod.dll" -Destination $release -Force
}
if (!$Install -and !$TestFlight) { return }
if (Get-Process -Name 'SimplePlanes 2' -ErrorAction SilentlyContinue) { throw 'Close SP2 before installing.' }
if (!(Test-Path -LiteralPath "$GameRoot\BepInEx\core\BepInEx.dll")) {
    $entries = 'BepInEx','winhttp.dll','doorstop_config.ini','.doorstop_version'
    foreach ($entry in $entries) {
        if (Test-Path -LiteralPath "$GameRoot\$entry") { throw "Existing loader file: $entry" }
    }
    foreach ($entry in $entries) {
        Copy-Item -LiteralPath "$loader\$entry" -Destination $GameRoot -Recurse
    }
}
foreach ($item in 'BepInEx\core\BepInEx.dll','winhttp.dll') {
    if ((Get-FileHash -LiteralPath "$loader\$item").Hash -ne (Get-FileHash -LiteralPath "$GameRoot\$item").Hash) {
        throw "Different loader detected: $item"
    }
}
New-Item -ItemType Directory -Force -Path $plugins | Out-Null
foreach ($mod in $mods) {
    $dest = "$plugins\$mod.dll"
    if (Test-Path -LiteralPath $dest) {
        if ((Get-FileHash -LiteralPath $dest).Hash -eq (Get-FileHash -LiteralPath "$release\$mod.dll").Hash) { continue }
        $backup = Join-Path $local ("backup\" + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
        New-Item -ItemType Directory -Force -Path $backup | Out-Null
        Copy-Item -LiteralPath $dest -Destination $backup
    }
    Copy-Item -LiteralPath "$release\$mod.dll" -Destination $dest -Force
}
if (!$TestFlight) { return }
$test = "$plugins\SP2Smoke.dll"
if (Test-Path -LiteralPath $test) { throw "Test plugin already exists: $test" }
$results = Join-Path $local ("tests\" + (Get-Date -Format 'yyyyMMdd-HHmmss-fff'))
New-Item -ItemType Directory -Path $results | Out-Null
$log = Join-Path $results 'player.log'
$start = [System.Diagnostics.ProcessStartInfo]::new()
$start.FileName = $exe
$start.WorkingDirectory = $GameRoot
$start.UseShellExecute = $false
$start.Arguments = '-logFile "' + $log + '"'
$start.EnvironmentVariables['SG_SP2_TEST'] = $results
if ($TestApproach) { $start.EnvironmentVariables['SG_SP2_APPROACH'] = '1' }
$start.EnvironmentVariables['SteamAppId'] = '2840470'
Copy-Item -LiteralPath "$PSScriptRoot\SmokeTest\bin\Release\net48\SP2Smoke.dll" -Destination $test
try {
    $process = [System.Diagnostics.Process]::Start($start)
    $process.WaitForExit()
    if ($process.ExitCode -ne 0 -or !(Select-String -LiteralPath $log -SimpleMatch 'PASS: solo flight' -Quiet)) {
        throw "Flight test failed. See $log"
    }
    Write-Output "Flight test passed. See $results"
} finally {
    if (!(Get-Process -Name 'SimplePlanes 2' -ErrorAction SilentlyContinue)) {
        Move-Item -LiteralPath $test -Destination $results
    }
}
