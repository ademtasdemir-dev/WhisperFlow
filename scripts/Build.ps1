<#
.SYNOPSIS
  Baut und testet WhisperFlow. Alle Caches und Temp-Dateien bleiben im Projektordner (.local).

.EXAMPLE
  pwsh scripts\Build.ps1 -Task All
  pwsh scripts\Build.ps1 -Task Test -Configuration Release
#>
param(
    [ValidateSet('Restore', 'Build', 'Test', 'Smoke', 'Clean', 'All', 'Publish', 'Installer')]
    [string]$Task = 'All',
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release'
)

$ErrorActionPreference = 'Stop'
$Root = Resolve-Path (Join-Path $PSScriptRoot '..')
$Local = Join-Path $Root '.local'
$Solution = Join-Path $Root 'WhisperFlow.slnx'

# --- Isolierte Umgebung: nichts außerhalb des Projektordners schreiben ---
$dirs = @{
    DOTNET_CLI_HOME          = Join-Path $Local 'dotnet-home'
    NUGET_PACKAGES           = Join-Path $Local 'nuget\packages'
    NUGET_HTTP_CACHE_PATH    = Join-Path $Local 'nuget\http-cache'
    NUGET_PLUGINS_CACHE_PATH = Join-Path $Local 'nuget\plugins-cache'
    TEMP                     = Join-Path $Local 'temp'
    TMP                      = Join-Path $Local 'temp'
}
foreach ($k in $dirs.Keys) {
    New-Item -ItemType Directory -Force -Path $dirs[$k] | Out-Null
    Set-Item -Path "env:$k" -Value $dirs[$k]
}
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
$env:MSBUILDDISABLENODEREUSE = '1'

function Invoke-Dotnet {
    & dotnet @args
    if ($LASTEXITCODE -ne 0) { throw "dotnet $($args -join ' ') fehlgeschlagen (Exit $LASTEXITCODE)." }
}

function Invoke-Clean {
    Get-ChildItem -Path (Join-Path $Root 'src'), (Join-Path $Root 'tests') -Directory -Recurse -Include bin, obj -ErrorAction SilentlyContinue |
        ForEach-Object { Remove-Item -Recurse -Force $_.FullName }
    $tr = Join-Path $Root 'TestResults'
    if (Test-Path $tr) { Remove-Item -Recurse -Force $tr }
    Write-Host '==> Clean fertig' -ForegroundColor Cyan
}

function Invoke-Smoke {
    # Startet die App ohne Fenster: initialisiert Daten, Datenbank, Themes und rendert die Shell in beiden Themes als PNG.
    $exe = Join-Path $Root "src\WhisperFlow.App\bin\$Configuration\net10.0-windows\win-x64\WhisperFlow.exe"
    if (-not (Test-Path $exe)) { throw "App nicht gebaut: $exe" }
    $dataDir = Join-Path $Local "smoke\$Configuration"
    if (Test-Path $dataDir) { Remove-Item -Recurse -Force $dataDir }
    $p = Start-Process -FilePath $exe -ArgumentList "--data-dir=`"$dataDir`"", '--smoke-test' -PassThru -Wait -NoNewWindow
    if ($p.ExitCode -ne 0) { throw "Smoke-Test fehlgeschlagen (Exit $($p.ExitCode)). Siehe $dataDir\logs" }
    Write-Host "==> Smoke-Test OK, Ergebnis in $dataDir" -ForegroundColor Green
    Get-Content (Join-Path $dataDir 'smoke-result.txt')
}

function Invoke-Publish {
    # Eigenständiges Paket (inkl. .NET-Laufzeit), nur Windows x64
    $out = Join-Path $Local 'publish\win-x64'
    if (Test-Path $out) { Remove-Item -Recurse -Force $out }
    Invoke-Dotnet publish (Join-Path $Root 'src\WhisperFlow.App\WhisperFlow.App.csproj') -c Release -r win-x64 --self-contained true `
        '-p:DebugType=none' '-p:DebugSymbols=false' -o $out
    foreach ($unused in @('runtimes\vulkan\linux-x64', 'runtimes\linux-x64', 'runtimes\win-arm64', 'runtimes\win-x86', 'runtimes\osx-x64', 'runtimes\osx-arm64')) {
        $p = Join-Path $out $unused
        if (Test-Path $p) { Remove-Item $p -Recurse -Force }
    }
    $size = (Get-ChildItem $out -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
    Write-Host ("==> Publish fertig: {0} ({1:N0} MB)" -f $out, $size) -ForegroundColor Green
}

function Invoke-Installer {
    $iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
        Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup 6 (ISCC.exe) nicht gefunden.' }
    [xml]$props = Get-Content (Join-Path $Root 'Directory.Build.props')
    $version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
    & $iscc "/DMyAppVersion=$version" (Join-Path $Root 'installer\WhisperFlow.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup fehlgeschlagen.' }
    Write-Host "==> Installer: $(Join-Path $Local "installer\WhisperFlow-Setup-$version.exe")" -ForegroundColor Green
}

switch ($Task) {
    'Publish'   { Invoke-Publish }
    'Installer' { Invoke-Publish; Invoke-Installer }
    'Restore' { Invoke-Dotnet restore $Solution }
    'Build'   { Invoke-Dotnet build $Solution -c $Configuration }
    'Test'    { Invoke-Dotnet test $Solution -c $Configuration --logger 'console;verbosity=normal' }
    'Smoke'   { Invoke-Smoke }
    'Clean'   { Invoke-Clean }
    'All' {
        Invoke-Clean
        Invoke-Dotnet restore $Solution
        Invoke-Dotnet build $Solution -c $Configuration --no-restore
        Invoke-Dotnet test $Solution -c $Configuration --no-build --logger 'console;verbosity=normal'
        Invoke-Smoke
    }
}
