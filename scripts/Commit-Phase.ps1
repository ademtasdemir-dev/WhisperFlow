<#
  Commit + Push einer abgeschlossenen Phase. Bricht ab, wenn der Remote nicht exakt das private
  WhisperFlow-Repository ist oder verbotene Pfade (_input, _reference, tools, .local, bin/obj, Modelle) im Commit wären.
#>
param([Parameter(Mandatory)] [string] $Message)
$ErrorActionPreference = 'Stop'
Set-Location (Split-Path $PSScriptRoot -Parent)

$expected = 'https://github.com/ademtasdemir-dev/WhisperFlow.git'
$remotes = git remote -v
$urls = $remotes | ForEach-Object { ($_ -split '\s+')[1] } | Select-Object -Unique
if ($remotes -match 'Sohbet') { throw 'ABBRUCH: Ein Remote zeigt auf Sohbet.' }
if (@($urls).Count -ne 1 -or $urls -ne $expected) { throw "ABBRUCH: Unerwarteter Remote: $remotes" }

git add -A
$staged = git diff --cached --name-only
$bad = $staged | Where-Object { $_ -match '^(_input|_reference|tools|\.local)/' -or $_ -match '(^|/)(bin|obj)/' -or $_ -match '\.(bin|gguf|ggml|wav|db)$' }
if ($bad) { git reset -q; throw "ABBRUCH: Verbotene Pfade im Commit: $($bad -join ', ')" }
if (-not $staged) { Write-Host 'Nichts zu committen.'; return }

$msgFile = Join-Path '.local' 'commitmsg.txt'
"$Message`n`nCo-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>" | Set-Content $msgFile -Encoding utf8NoBOM
git commit -q -F $msgFile
git push -q origin main
git log --oneline -1
git status -sb | Select-Object -First 1
