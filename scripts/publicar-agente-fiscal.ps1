param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64"
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$agentProj = Join-Path $repoRoot "Tyted.FiscalAgent\Tyted.FiscalAgent.csproj"
$stageDir = Join-Path $env:TEMP ("TytedFiscalAgent_publish_" + [Guid]::NewGuid().ToString("N"))
$destDir = Join-Path $repoRoot "Tyted.API\App_Data\FiscalAgent"
$destZip = Join-Path $destDir "TytedFiscalAgent-win-x64.zip"

try {
    Write-Host "Publicando Tyted.FiscalAgent ($Configuration / $Runtime, self-contained)..." -ForegroundColor Cyan
    New-Item -ItemType Directory -Path $stageDir -Force | Out-Null
    New-Item -ItemType Directory -Path $destDir -Force | Out-Null

    dotnet publish $agentProj `
        -c $Configuration `
        -r $Runtime `
        --self-contained true `
        -p:PublishSingleFile=false `
        -o $stageDir

    if ($LASTEXITCODE -ne 0) {
        throw "Error ejecutando dotnet publish sobre $agentProj."
    }

    if (Test-Path $destZip) {
        Remove-Item $destZip -Force
    }

    Write-Host "Empaquetando $destZip ..." -ForegroundColor Cyan
    Compress-Archive -Path (Join-Path $stageDir "*") -DestinationPath $destZip -Force

    Write-Host "[OK] Paquete base generado en: $destZip" -ForegroundColor Green
}
finally {
    if (Test-Path $stageDir) {
        Remove-Item $stageDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
