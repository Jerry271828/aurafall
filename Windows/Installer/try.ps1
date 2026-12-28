# Installs Jarvis for this user, starts it, installs over the running one, and removes it again.
param([Parameter(Mandatory)] [string] $Setup)
$ErrorActionPreference = 'Stop'
$app = "$env:LOCALAPPDATA\Programs\Jarvis\Jarvis.exe"
$run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function Check($isTrue, $what) { if ($isTrue) { "ok: $what" } else { throw "Not so: $what" } }
function Install { $p = Start-Process $Setup '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=$env:TEMP\setup.log" -PassThru -Wait; Check ($p.ExitCode -eq 0) "the installer finished ($($p.ExitCode))" }

Install
Check (Test-Path $app) 'the program is in the user''s own folder'
Check (Test-Path "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Jarvis.lnk") 'it is in the Start menu'
$p = Start-Process $app -PassThru
Start-Sleep 8
Check (!$p.HasExited) 'it runs'
"memory: $([math]::Round((Get-Process -Id $p.Id).WorkingSet64 / 1MB)) MB"
Install
Check ($p.WaitForExit(15000)) 'the old one closed for the new one'
$p = Start-Process $app '--quiet' -PassThru
Start-Sleep 5
Check (!$p.HasExited) 'the new one runs'
New-Item "$env:APPDATA\Jarvis" -ItemType Directory -Force | Out-Null
Set-Content "$env:APPDATA\Jarvis\settings.json" '{}'
if (!(Test-Path $run)) { New-Item $run -Force | Out-Null }
New-ItemProperty $run -Name Jarvis -Value "`"$app`" --quiet" -Force | Out-Null
$u = Start-Process (Get-ChildItem (Split-Path $app) -Filter unins*.exe).FullName '/VERYSILENT', '/SUPPRESSMSGBOXES' -PassThru -Wait
Start-Sleep 3
Check (!(Test-Path $app)) 'the program is gone'
Check (!(Get-ItemProperty $run).Jarvis) 'it no longer starts with Windows'
Check (Test-Path "$env:APPDATA\Jarvis\settings.json") 'settings are kept unless the user says otherwise'
