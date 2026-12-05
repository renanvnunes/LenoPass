# Gera o LenoPass para Windows (x64) em dist/: pasta, .zip e, com -Installer, o instalador .exe.
# Uso: powershell -ExecutionPolicy Bypass -File packaging/build-windows.ps1 [-NoAot] [-Installer]
#
# Por padrão compila com Native AOT, que requer as ferramentas de C++ do Visual Studio (carga de
# trabalho "Desenvolvimento para desktop com C++"; já vem no GitHub Actions). Sem elas, use -NoAot:
# gera um executável único autocontido (maior, mas não precisa de C++).
#
# -Installer gera também o instalador com o Inno Setup 6 (winget install JRSoftware.InnoSetup).
param([switch]$NoAot, [switch]$Installer)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/LenoPass/LenoPass.csproj'
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$name = "LenoPass_${version}_win-x64"
$dist = Join-Path $root 'dist'
$publish = Join-Path $dist 'publish-win'
$out = Join-Path $dist $name
$zip = Join-Path $dist "$name.zip"
$setup = Join-Path $dist "$name-setup.exe"

# Procura o compilador do Inno Setup antes de compilar, para falhar logo se ele não existir
$iscc = $null
if ($Installer) {
    $iscc = @(
        (Get-Command iscc.exe -ErrorAction SilentlyContinue).Source,
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe"
    ) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup 6 não encontrado. Instale com: winget install JRSoftware.InnoSetup' }
}

Write-Host "==> LenoPass $version"
Remove-Item -Recurse -Force $publish, $out, $zip, $setup -ErrorAction SilentlyContinue

if ($NoAot) {
    Write-Host '==> Compilando (autocontido, sem Native AOT)'
    dotnet publish $project -c Release -r win-x64 -o $publish --nologo -v quiet --self-contained `
        -p:PublishAot=false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
} else {
    Write-Host '==> Compilando (Native AOT)'
    dotnet publish $project -c Release -r win-x64 -o $publish --nologo -v quiet
}
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish falhou' }

# Executável e bibliotecas nativas (sem os símbolos de depuração .pdb)
New-Item -ItemType Directory -Force $out | Out-Null
Copy-Item (Join-Path $publish 'LenoPass.exe') $out
Get-ChildItem $publish -Filter '*.dll' | Copy-Item -Destination $out
Copy-Item (Join-Path $root 'LICENSE') (Join-Path $out 'LICENSE.txt')

Write-Host '==> Empacotando (.zip)'
Compress-Archive -Path (Join-Path $out '*') -DestinationPath $zip
Write-Host ('    {0} ({1:N1} MB)' -f $zip, ((Get-Item $zip).Length / 1MB))

if ($Installer) {
    Write-Host '==> Gerando o instalador (Inno Setup)'
    & $iscc /Q "/DAppVersion=$version" "/DSourceDir=$out" "/DOutputDir=$dist" (Join-Path $PSScriptRoot 'LenoPass.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup falhou' }
    Write-Host ('    {0} ({1:N1} MB)' -f $setup, ((Get-Item $setup).Length / 1MB))
}

Write-Host '==> Pronto'
