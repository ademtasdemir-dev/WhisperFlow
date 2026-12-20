<#
.SYNOPSIS
  Automatische Abnahme des Installers: installiert still in einen Testordner, prüft die installierte App und deinstalliert vollständig.
.DESCRIPTION
  Damit eine vorhandene echte Installation unberührt bleibt, wird aus demselben Installer-Skript und denselben Programmdateien
  eine Testvariante mit eigener AppId gebaut (Programmeintrag „… – Abnahmetest“).
  Alle Daten liegen im Testordner (--data-dir), nichts in %LocalAppData%\WhisperFlow. Gestartet und beendet werden nur
  Prozesse, die dieses Skript selbst startet (per Prozess-ID). Ergebnis: .local\qa\abnahme.txt, Exit-Code 0 = bestanden.
  Hinweis: Der Audio-Selbsttest spielt kurze, leise Töne hörbar ab und öffnet die Mikrofone kurz (nur Pegel).
#>
param([string]$Setup)

$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $PSScriptRoot
if (-not $Setup) { $Setup = Get-ChildItem (Join-Path $Root '.local\installer') -Filter 'WhisperFlow-Setup-*.exe' | Sort-Object LastWriteTime | Select-Object -Last 1 -ExpandProperty FullName }
$T = Join-Path $Root '.local\installtest'
$Qa = Join-Path $Root '.local\qa'
$App = Join-Path $T 'app'
$Exe = Join-Path $App 'WhisperFlow.exe'
$Data = Join-Path $T 'data'
$RealKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{6E2A9C47-1F3B-4D8E-A5C2-9B7D0E4F1A63}_is1'
$QaAppId = '{{3C8D5B21-7A4E-4F96-B0D3-5E1A9C7F2B48}'
$UninstKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{3C8D5B21-7A4E-4F96-B0D3-5E1A9C7F2B48}_is1'
$RunKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$Report = [System.Collections.Generic.List[string]]::new()
$Failures = 0
$Started = [System.Collections.Generic.List[int]]::new()

Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class WinQa {
    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    struct RECT { public int L, T, R, B; }
    public static List<string> Visible(int pid) {
        var list = new List<string>(); IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) => {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p == pid && IsWindowVisible(h)) {
                RECT r; GetWindowRect(h, out r);
                if (r.R - r.L > 1 && r.B - r.T > 1) {
                    var sb = new StringBuilder(256); GetWindowText(h, sb, 256);
                    list.Add(sb.ToString() + " (" + (r.R - r.L) + "x" + (r.B - r.T) + ")");
                    if (sb.ToString() == "WhisperFlow") found = h;
                }
            }
            return true; }, IntPtr.Zero);
        return list;
    }
    public static IntPtr MainOf(int pid) {
        IntPtr found = IntPtr.Zero;
        EnumWindows((h, l) => {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p == pid) { var sb = new StringBuilder(256); GetWindowText(h, sb, 256); if (sb.ToString() == "WhisperFlow") found = h; }
            return true; }, IntPtr.Zero);
        return found;
    }
}
'@

function Step([string]$Name, [scriptblock]$Body) {
    try {
        $detail = & $Body
        $Report.Add("OK   $Name" + $(if ($detail) { ": $detail" } else { '' }))
    } catch {
        $script:Failures++
        $Report.Add("FAIL $Name`: $($_.Exception.Message)")
    }
}

function Assert([bool]$Cond, [string]$Msg) { if (-not $Cond) { throw $Msg } }

function Start-App([string[]]$Arguments) {
    $p = Start-Process $Exe -ArgumentList $Arguments -PassThru
    $Started.Add($p.Id)
    return $p
}

function Wait-Until([scriptblock]$Cond, [int]$Seconds = 20) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    while ($sw.Elapsed.TotalSeconds -lt $Seconds) { if (& $Cond) { return $true }; Start-Sleep -Milliseconds 250 }
    return $false
}

function Stop-Started {
    foreach ($id in $Started) { Get-Process -Id $id -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue }
    $Started.Clear()
}

function Sounds-Json { (Get-Content (Join-Path $Data 'settings.json') -Raw | ConvertFrom-Json).General.Sounds | ConvertTo-Json -Depth 5 -Compress }

New-Item -ItemType Directory -Force $Qa | Out-Null
Remove-Item -Recurse -Force $T -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $T | Out-Null

# Sicherheitsprüfung vor jeder Installation: Die Test-Deinstallation entfernt den Autostart-Wert „WhisperFlow“.
if ($null -ne (Get-ItemProperty $RunKey -Name WhisperFlow -ErrorAction SilentlyContinue)) {
    Write-Error 'Abbruch: Ein Autostart-Eintrag „WhisperFlow“ existiert (echte Installation). Die Test-Deinstallation würde ihn entfernen.'
    exit 2
}
if (Test-Path $UninstKey) { Write-Error 'Abbruch: Eine frühere Abnahme-Installation ist noch registriert.'; exit 2 }

# Testvariante des Installers: gleiches Skript, gleiche Programmdateien, nur eigene AppId
$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
$version = ([xml](Get-Content (Join-Path $Root 'Directory.Build.props'))).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$qaOut = Join-Path $Qa 'installer'
& $iscc /Q "/DMyAppVersion=$version" "/DAppIdValue=$QaAppId" "/DDisplaySuffix= – Abnahmetest" "/DOutputDir=$qaOut" (Join-Path $Root 'installer\WhisperFlow.iss') | Out-Null
if ($LASTEXITCODE -ne 0) { Write-Error 'Testvariante des Installers konnte nicht gebaut werden.'; exit 2 }
$RealSetup = $Setup
$Setup = Join-Path $qaOut "WhisperFlow-Setup-$version.exe"

$Report.Add("WhisperFlow Abnahme $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
$Report.Add("Echter Installer: $(Split-Path $RealSetup -Leaf), SHA-256 $((Get-FileHash $RealSetup -Algorithm SHA256).Hash)")
$Report.Add("Getestet wird die Testvariante (gleiches Skript, gleiche Programmdateien, eigene AppId): SHA-256 $((Get-FileHash $Setup -Algorithm SHA256).Hash)")
$realBefore = if (Test-Path $RealKey) { Get-ItemProperty $RealKey | Select-Object * -ExcludeProperty PS* | ConvertTo-Json -Compress } else { '' }
if ($realBefore) { $Report.Add("INFO Echte Installation vorhanden ($((Get-ItemProperty $RealKey).InstallLocation)) – bleibt unberührt") }

try {

    Step 'Installation (still, pro Nutzer, Testordner)' {
        $p = Start-Process $Setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/CURRENTUSER', "/DIR=`"$App`"", '/NOICONS', '/TASKS=""', "/LOG=`"$T\setup.log`"" -Wait -PassThru
        Assert ($p.ExitCode -eq 0) "Setup Exit $($p.ExitCode)"
        Assert (Test-Path $Exe) 'WhisperFlow.exe fehlt'
        $v = (Get-Item $Exe).VersionInfo
        "Exit 0, $((Get-ChildItem $App -Recurse -File).Count) Dateien, Version $($v.ProductVersion)"
    }

    Step 'Smoke-Test der installierten App' {
        $d = Join-Path $T 'smoke'
        $p = Start-Process $Exe -ArgumentList '--smoke-test', "--data-dir=`"$d`"" -Wait -PassThru
        $res = Get-Content (Join-Path $d 'smoke-result.txt')
        Assert ($p.ExitCode -eq 0) ("Exit $($p.ExitCode): " + (($res | Select-String 'FAIL') -join ' | '))
        "$(($res | Select-String '^OK').Count) Prüfungen bestanden"
    }

    Step 'Audio-Selbsttest der installierten App (Töne, WAV, Lautstärke, Speicherung, Mikrofon, Hinweise)' {
        $p = Start-Process $Exe -ArgumentList '--selftest-audio', "--data-dir=`"$Data`"" -Wait -PassThru
        $res = Get-Content (Join-Path $Data 'selftest-audio.txt')
        Copy-Item (Join-Path $Data 'selftest-audio.txt') (Join-Path $Qa 'selftest-audio.txt') -Force
        Assert ($p.ExitCode -eq 0) ("Exit $($p.ExitCode): " + (($res | Select-String 'FAIL') -join ' | '))
        "$(($res | Select-String '^OK').Count) Prüfbereiche bestanden (Details: .local\qa\selftest-audio.txt)"
    }

    $soundsBefore = if (Test-Path (Join-Path $Data 'settings.json')) { Sounds-Json } else { 'fehlt' }
    $first = $null
    Step 'Normaler Start: Hauptfenster erscheint, keine weiteren Fenster' {
        $script:first = Start-App @("--data-dir=`"$Data`"")
        Assert (Wait-Until { [WinQa]::Visible($first.Id) | Where-Object { $_ -like 'WhisperFlow (*' } }) 'Hauptfenster erscheint nicht'
        Start-Sleep 3
        $first.Refresh()
        Assert (-not $first.HasExited) 'Prozess beendet sich'
        Assert $first.Responding 'reagiert nicht'
        $wins = [WinQa]::Visible($first.Id)
        Assert ($wins.Count -eq 1) ("sichtbare Fenster: " + ($wins -join ', '))
        "sichtbar: $($wins -join ', ')"
    }

    Step 'Schließen mit X: läuft im Infobereich weiter, kein Hinweis, kein Fenster' {
        $h = [WinQa]::MainOf($first.Id)
        Assert ($h -ne [IntPtr]::Zero) 'Hauptfenster nicht gefunden'
        [void][WinQa]::PostMessage($h, 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
        Start-Sleep 3
        $first.Refresh()
        Assert (-not $first.HasExited) 'Prozess wurde beendet statt in den Infobereich'
        $wins = [WinQa]::Visible($first.Id)
        Assert ($wins.Count -eq 0) ("noch sichtbar: " + ($wins -join ', '))
        $log = Get-ChildItem (Join-Path $Data 'logs') -File | Get-Content
        Assert (-not ($log | Select-String 'Hinweis angezeigt')) 'Hinweis-Blase wurde angezeigt'
        'Prozess läuft, 0 sichtbare Fenster, keine Hinweis-Blase im Log'
    }

    Step 'Zweiter Start: holt das laufende Fenster nach vorn, kein zweiter Prozess' {
        $second = Start-App @("--data-dir=`"$Data`"")
        Assert (Wait-Until { $second.HasExited } 15) 'zweite Instanz bleibt offen'
        Assert (Wait-Until { ([WinQa]::Visible($first.Id)).Count -eq 1 } 10) 'Hauptfenster erscheint nicht wieder'
        "zweite Instanz beendet (Exit $($second.ExitCode)), erstes Fenster wieder sichtbar"
    }

    Step 'Einstellungen beim Start nicht überschrieben' {
        Assert ((Sounds-Json) -eq $soundsBefore) 'Ton-Einstellungen nach dem Start verändert'
        $s = Get-Content (Join-Path $Data 'settings.json') -Raw | ConvertFrom-Json
        "Lautstärke $($s.General.Sounds.Volume), Abbruch $($s.General.Sounds.Cancel.Enabled), Start $($s.General.Sounds.Start.Sound) unverändert"
    }

    Step 'Neustart nach hartem Beenden (Absturz simuliert)' {
        Stop-Started
        Start-Sleep 1
        $p = Start-App @("--data-dir=`"$Data`"")
        Assert (Wait-Until { ([WinQa]::Visible($p.Id)).Count -ge 1 }) 'Start nach Absturz ohne Fenster'
        Start-Sleep 2
        $wins = [WinQa]::Visible($p.Id)
        Assert ($wins.Count -eq 1) ("sichtbare Fenster: " + ($wins -join ', '))
        Assert ((Sounds-Json) -eq $soundsBefore) 'Einstellungen nach Neustart verändert'
        Stop-Started
        'startet normal, ein Fenster, Einstellungen erhalten'
    }

    Step 'Start mit --minimized (Autostart): kein Fenster' {
        $p = Start-App @('--minimized', "--data-dir=`"$Data`"")
        Start-Sleep 5
        $p.Refresh()
        Assert (-not $p.HasExited) 'Prozess beendet sich'
        $wins = [WinQa]::Visible($p.Id)
        Assert ($wins.Count -eq 0) ("sichtbar: " + ($wins -join ', '))
        Stop-Started
        'läuft unsichtbar im Infobereich'
    }

    Step 'Reguläres Beenden (Schließen-Verhalten „beenden“): Prozess endet sauber' {
        $j = Get-Content (Join-Path $Data 'settings.json') -Raw | ConvertFrom-Json
        $j.General.CloseToTray = $false
        $j | ConvertTo-Json -Depth 20 | Set-Content (Join-Path $Data 'settings.json') -Encoding utf8
        $p = Start-App @("--data-dir=`"$Data`"")
        Assert (Wait-Until { [WinQa]::MainOf($p.Id) -ne [IntPtr]::Zero -and ([WinQa]::Visible($p.Id)).Count -ge 1 }) 'Hauptfenster erscheint nicht'
        Start-Sleep 2
        [void][WinQa]::PostMessage([WinQa]::MainOf($p.Id), 0x0010, [IntPtr]::Zero, [IntPtr]::Zero)
        Assert (Wait-Until { $p.HasExited } 15) 'Prozess endet nicht'
        $s = Get-Content (Join-Path $Data 'settings.json') -Raw | ConvertFrom-Json
        Assert ($s.General.CloseToTray -eq $false) 'Einstellung CloseToTray nicht erhalten'
        Assert ((Sounds-Json) -eq $soundsBefore) 'Ton-Einstellungen verändert'
        $Started.Remove($p.Id) | Out-Null
        "beendet mit Exit $($p.ExitCode), Einstellungen erhalten"
    }

    Step 'Protokoll: keine Fehler oder Warnungen' {
        $files = Get-ChildItem (Join-Path $Data 'logs'), (Join-Path $T 'smoke\logs') -File -ErrorAction SilentlyContinue
        $bad = $files | Select-String -Pattern '\b(ERROR|FEHLER|WARN|Exception)\b' -CaseSensitive
        foreach ($file in $files) { Copy-Item $file.FullName (Join-Path $Qa ("log-" + $file.Directory.Parent.Name + "-" + $file.Name)) -Force }
        Assert (-not $bad) (($bad | Select-Object -First 5 | ForEach-Object { $_.Line }) -join ' | ')
        $starts = ($files | Select-String 'startet\. Datenordner').Count
        "$($files.Count) Protokolldateien, $starts Starts protokolliert, 0 Fehler/Warnungen"
    }

    Step 'Alle Testprozesse nutzten ausschließlich den Testdatenordner' {
        $lines = Get-ChildItem (Join-Path $Data 'logs'), (Join-Path $T 'smoke\logs') -File -ErrorAction SilentlyContinue | Select-String 'startet\. Datenordner: (.+?)\. Smoke'
        Assert ($lines.Count -gt 0) 'keine Startzeilen im Protokoll'
        $foreign = $lines | Where-Object { -not $_.Matches[0].Groups[1].Value.StartsWith($T, [StringComparison]::OrdinalIgnoreCase) }
        Assert (-not $foreign) ('fremder Datenordner: ' + ($foreign | Select-Object -First 1).Line)
        "$($lines.Count) Starts, alle unter $T"
    }
}
finally {
    Stop-Started
    Step 'Deinstallation (still) und vollständige Bereinigung' {
        $un = Join-Path $App 'unins000.exe'
        Assert (Test-Path $un) 'Deinstallationsprogramm fehlt'
        $p = Start-Process $un -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
        Assert ($p.ExitCode -eq 0) "Exit $($p.ExitCode)"
        [void](Wait-Until { -not (Test-Path $Exe) } 30)
        Start-Sleep 2
        Assert (-not (Test-Path $App)) 'Programmordner bleibt zurück'
        Assert (-not (Test-Path $UninstKey)) 'Programmeintrag bleibt zurück'
        Assert ($null -eq (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name WhisperFlow -ErrorAction SilentlyContinue)) 'Autostart-Wert bleibt zurück'
        $realAfter = if (Test-Path $RealKey) { Get-ItemProperty $RealKey | Select-Object * -ExcludeProperty PS* | ConvertTo-Json -Compress } else { '' }
        Assert ($realAfter -eq $realBefore) 'Programmeintrag der echten Installation verändert'
        Remove-Item -Recurse -Force $T
        'Programmordner, Programmeintrag, Autostart entfernt; Testordner gelöscht; echte Installation unverändert'
    }
}

$Report.Add($(if ($Failures -eq 0) { 'ERGEBNIS: BESTANDEN' } else { "ERGEBNIS: NICHT BESTANDEN ($Failures Fehler)" }))
$Report | Set-Content (Join-Path $Qa 'abnahme.txt') -Encoding utf8
$Report
exit $(if ($Failures -eq 0) { 0 } else { 1 })
