param(
    [Parameter(Mandatory = $true)][ValidatePattern('^[a-z0-9_-]{1,32}$')][string[]]$Name,
    [Parameter(Mandatory = $true)][string[]]$ProfilePath,
    [string]$OutDir = 'paket'
)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$names = @($Name)
$profiles = @($ProfilePath)
if ($profiles.Count -eq 1 -and $names.Count -gt 1) { $profiles = @($profiles[0]) * $names.Count }
if ($profiles.Count -ne $names.Count) { throw 'Name ve ProfilePath listeleri aynı sayıda olmalı (tek profil yolu tüm adlar için kullanılabilir).' }
$resolvedProfiles = @($profiles | ForEach-Object { (Resolve-Path -LiteralPath $_).Path })
$examplesAppsPath = Join-Path $repo 'examples/apps'
$guidePath = Join-Path $repo 'KURULUM.txt'
foreach ($inputPath in @($resolvedProfiles) + @($guidePath)) {
    if (-not (Test-Path -LiteralPath $inputPath -PathType Leaf)) { throw "Gerekli dosya bulunamadı: $inputPath" }
}
if (-not (Test-Path -LiteralPath $examplesAppsPath -PathType Container)) { throw "Gerekli klasör bulunamadı: $examplesAppsPath" }
$publishDir = Join-Path ([System.IO.Path]::GetTempPath()) ("AppTunnel-publish-" + [guid]::NewGuid().ToString('N'))
$stageDir = Join-Path ([System.IO.Path]::GetTempPath()) ("AppTunnel-package-" + [guid]::NewGuid().ToString('N'))
try {
    dotnet publish (Join-Path $repo 'app/AppTunnel.App/AppTunnel.App.csproj') -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:PublishTrimmed=false -p:NuGetAudit=false -o $publishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish başarısız: $LASTEXITCODE" }
    $builtExe = Join-Path $publishDir 'AppTunnel.exe'
    if (-not (Test-Path -LiteralPath $builtExe)) { throw 'Yayınlanan AppTunnel.exe bulunamadı.' }
    New-Item -ItemType Directory -Force -Path $stageDir | Out-Null
    Copy-Item -LiteralPath $builtExe -Destination (Join-Path $stageDir 'AppTunnel.exe')
    $stageExamples = Join-Path $stageDir 'examples'
    New-Item -ItemType Directory -Force -Path $stageExamples | Out-Null
    Copy-Item -LiteralPath $examplesAppsPath -Destination (Join-Path $stageExamples 'apps') -Recurse
    Copy-Item -LiteralPath $guidePath -Destination (Join-Path $stageDir 'KURULUM.txt')
    $output = if ([System.IO.Path]::IsPathRooted($OutDir)) { $OutDir } else { Join-Path $repo $OutDir }
    New-Item -ItemType Directory -Force -Path $output | Out-Null
    for ($index = 0; $index -lt $names.Count; $index++) {
        $conf = Join-Path $stageDir ($names[$index] + '.conf')
        Copy-Item -LiteralPath $resolvedProfiles[$index] -Destination $conf
        $zip = Join-Path $output ("AppTunnel-" + $names[$index] + '.zip')
        Compress-Archive -Path (Join-Path $stageDir '*') -DestinationPath $zip -CompressionLevel Optimal -Force
        Remove-Item -LiteralPath $conf -Force
        Write-Output "Paket oluşturuldu: $zip"
    }
}
finally {
    Remove-Item -LiteralPath $publishDir, $stageDir -Recurse -Force -ErrorAction SilentlyContinue
}
