param(
    [switch]$Lite,
    [switch]$Both
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

if ($Lite -and $Both) {
    throw "Use apenas -Lite ou -Both, não ambos ao mesmo tempo."
}

if (-not $Lite) {
    $expectedDrivers = @(
        "ViGEmBus*.exe",
        "HidHide*.exe",
        "USBip*.exe",
        "vJoySetup*.exe"
    )
    foreach ($pattern in $expectedDrivers) {
        $match = Get-ChildItem -Path (Join-Path $root "drivers") -Filter $pattern -File -ErrorAction SilentlyContinue | Select-Object -First 1
        if (-not $match) {
            throw "Instalador obrigatório não encontrado em drivers\$pattern. Use -Lite para compilar sem drivers embutidos."
        }
    }
}

Write-Host "=== 1/4 Executando testes unitários ===" -ForegroundColor Cyan
dotnet test WheelBridge.sln -c Release
if ($LASTEXITCODE -ne 0) {
    throw "Falha nos testes unitários. Abortando publicação."
}

$releaseDir = Join-Path $root "release"
if (Test-Path $releaseDir) {
    Remove-Item $releaseDir -Recurse -Force
}
New-Item -ItemType Directory -Path $releaseDir | Out-Null

function Publish-Variant {
    param(
        [bool]$EmbedDrivers,
        [string]$OutputName,
        [string]$Label
    )

    $embedFlag = if ($EmbedDrivers) { "true" } else { "false" }
    $tmpDir = Join-Path $releaseDir ("_tmp_" + [Guid]::NewGuid().ToString("N"))
    New-Item -ItemType Directory -Path $tmpDir | Out-Null

    try {
        # Clear App's win-x64 intermediate DLL/caches so changing EmbedDrivers always updates embedded resources
        $appRidObj = Join-Path $root "src\WheelBridge.App\obj\Release\net8.0-windows\win-x64"
        if (Test-Path $appRidObj) {
            Remove-Item $appRidObj -Recurse -Force -ErrorAction SilentlyContinue
        }

        Write-Host "=== Publicando $OutputName ($Label, win-x64 single-file) ===" -ForegroundColor Cyan
        dotnet publish "src\WheelBridge.App\WheelBridge.App.csproj" `
            -c Release `
            -r win-x64 `
            --self-contained true `
            -p:PublishSingleFile=true `
            -p:IncludeNativeLibrariesForSelfExtract=true `
            -p:IncludeAllContentForSelfExtract=true `
            -p:EnableCompressionInSingleFile=true `
            -p:SatelliteResourceLanguages=pt-BR `
            -p:EmbedDrivers=$embedFlag `
            -p:DebugType=none `
            -p:DebugSymbols=false `
            -o $tmpDir | Out-Host

        if ($LASTEXITCODE -ne 0) {
            throw "Falha ao publicar $OutputName ($Label)."
        }

        $builtExe = Join-Path $tmpDir "WheelBridge.exe"
        if (-not (Test-Path $builtExe)) {
            throw "WheelBridge.exe não foi gerado em $tmpDir."
        }

        $destExe = Join-Path $releaseDir $OutputName
        Move-Item -Path $builtExe -Destination $destExe -Force
        return $destExe
    }
    finally {
        if (Test-Path $tmpDir) {
            Remove-Item $tmpDir -Recurse -Force -ErrorAction SilentlyContinue
        }
    }
}

Write-Host "=== 2/4 Publicando executáveis ===" -ForegroundColor Cyan
$published = @()
if ($Both) {
    $published += Publish-Variant -EmbedDrivers $true -OutputName "WheelBridge.exe" -Label "All-in-One (com 4 drivers embutidos)"
    $published += Publish-Variant -EmbedDrivers $false -OutputName "WheelBridge-Lite.exe" -Label "Lite (online)"
}
elseif ($Lite) {
    $published += Publish-Variant -EmbedDrivers $false -OutputName "WheelBridge.exe" -Label "Lite (online)"
}
else {
    $published += Publish-Variant -EmbedDrivers $true -OutputName "WheelBridge.exe" -Label "All-in-One (com 4 drivers embutidos)"
}

Write-Host "=== 3/4 Gerando SHA256SUMS.txt ===" -ForegroundColor Cyan
$hashLines = foreach ($exePath in $published) {
    $hashObj = Get-FileHash -Path $exePath -Algorithm SHA256
    "$($hashObj.Hash.ToLowerInvariant())  $(Split-Path $exePath -Leaf)"
}
$sumsPath = Join-Path $releaseDir "SHA256SUMS.txt"
Set-Content -Path $sumsPath -Value $hashLines -Encoding UTF8

$files = Get-ChildItem -Path $releaseDir -File
$expectedNames = @($published | ForEach-Object { Split-Path $_ -Leaf }) + @("SHA256SUMS.txt")
$unexpected = $files | Where-Object { $expectedNames -notcontains $_.Name }
if ($unexpected -or $files.Count -ne $expectedNames.Count) {
    $names = ($files | Select-Object -ExpandProperty Name) -join ", "
    throw "Conteúdo inesperado em release\: $names"
}

Write-Host "=== 4/4 Sucesso! ===" -ForegroundColor Green
foreach ($exePath in $published) {
    $sizeMb = [Math]::Round((Get-Item $exePath).Length / 1MB, 2)
    $name = Split-Path $exePath -Leaf
    Write-Host "  $name ($sizeMb MB)" -ForegroundColor Green
}
foreach ($line in $hashLines) {
    Write-Host "  SHA-256: $line" -ForegroundColor Green
}
