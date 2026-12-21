[CmdletBinding()]
param([string]$EditorVersion = '2022.3.9f1')
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot "..\_local\StormBundle-$EditorVersion"
foreach ($name in 'Assets\Editor','ProjectSettings','Packages') {
    New-Item -ItemType Directory -Force -Path (Join-Path $project $name) | Out-Null
}
Set-Content -LiteralPath "$project\ProjectSettings\ProjectVersion.txt" -Value "m_EditorVersion: $EditorVersion" -Encoding ascii
Set-Content -LiteralPath "$project\Packages\manifest.json" -Value '{"dependencies": {"com.unity.modules.assetbundle":"1.0.0"}}' -Encoding ascii
Copy-Item -LiteralPath "$PSScriptRoot\Storm.shader" -Destination "$project\Assets" -Force
Copy-Item -LiteralPath "$PSScriptRoot\StormBundle.cs" -Destination "$project\Assets\Editor" -Force
unity run $project --editor-version $EditorVersion --timeout 240 --log-file "$project\build.log" --no-tail -- -executeMethod StormBundle.Build
if ($LASTEXITCODE -ne 0 -or (Select-String -LiteralPath "$project\build.log" -SimpleMatch 'All SubShaders were stripped' -Quiet) -or !(Select-String -LiteralPath "$project\build.log" -SimpleMatch 'SP2 weather bundle built' -Quiet)) {
    throw "Weather bundle failed. See $project\build.log"
}
Copy-Item -LiteralPath "$project\Output\storm.bundle" -Destination "$PSScriptRoot\storm.bundle" -Force
