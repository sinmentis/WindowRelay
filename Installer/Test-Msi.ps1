<#
  Smoke test for WindowRelay.msi: install, same-version upgrade, uninstall, takeover of a former NSIS install,
  custom folder with an explicit language, and the shared-folder uninstall guard.
  Usage: Installer\Test-Msi.ps1 -Msi Installer\bin\x64\Release\WindowRelay.msi
  Refuses to run if WindowRelay is already installed or registered for the current user.
#>
param([Parameter(Mandatory)][string]$Msi)

$ErrorActionPreference = 'Stop'
$Msi = (Resolve-Path $Msi).Path
$installDir = Join-Path $env:LOCALAPPDATA 'WindowRelay'
$exe = Join-Path $installDir 'WindowRelay.exe'
$shortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'WindowRelay\WindowRelay.lnk'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$hostKeys = 'HKCU:\Software\Google\Chrome\NativeMessagingHosts\com.sinmentis.windowrelay',
            'HKCU:\Software\Microsoft\Edge\NativeMessagingHosts\com.sinmentis.windowrelay'
$msiKey = 'HKCU:\Software\WindowRelay\Msi'
$logDir = Join-Path ([IO.Path]::GetTempPath()) 'WindowRelay-msi-test'

function Assert($condition, $message) {
    if (-not $condition) { throw "FAILED: $message" }
    Write-Host "ok - $message"
}

function Invoke-Msiexec($name, [string[]]$arguments) {
    $log = Join-Path $logDir "$name.log"
    $p = Start-Process msiexec.exe -ArgumentList ($arguments + '/qn', '/norestart', '/l*v', "`"$log`"") -Wait -PassThru
    Assert ($p.ExitCode -eq 0) "$name exit code 0 (was $($p.ExitCode), log: $log)"
}

function Get-Autostart { (Get-ItemProperty $runKey -Name WindowRelay -ErrorAction SilentlyContinue).WindowRelay }

if ((Test-Path $installDir) -or (Get-Autostart) -or ($hostKeys | Where-Object { Test-Path $_ }) -or
    (Test-Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WindowRelay')) {
    throw 'WindowRelay is already installed or registered for this user; refusing to touch it.'
}
New-Item -ItemType Directory -Force $logDir | Out-Null
# Fresh CI images may not have a Run key yet; the app creates it on demand.
if (-not (Test-Path $runKey)) { New-Item -Force $runKey | Out-Null }

Invoke-Msiexec 'install' '/i', "`"$Msi`""
Assert (Test-Path $exe) 'WindowRelay.exe installed'
Assert (Test-Path (Join-Path $installDir 'BrowserExtension\manifest.json')) 'browser extension installed'
Assert (Test-Path $shortcut) 'Start menu shortcut created'
Assert ((Get-ItemProperty $msiKey).InstallDir -eq "$installDir\") 'install folder registered'

# Simulate what the app and in-app updater write at runtime.
Set-ItemProperty $runKey -Name WindowRelay -Value "`"$exe`" --autostart"
$hostKeys | ForEach-Object { New-Item -Force $_ | Out-Null }
Set-Content (Join-Path $installDir 'WindowRelay.exe.0123.old') 'leftover'

Invoke-Msiexec 'upgrade' '/i', "`"$Msi`""
Assert (Test-Path $exe) 'WindowRelay.exe present after upgrade'
Assert ((Get-Autostart) -eq "`"$exe`" --autostart") 'autostart kept on upgrade'
Assert (-not ($hostKeys | Where-Object { -not (Test-Path $_) })) 'browser host registration kept on upgrade'

Invoke-Msiexec 'uninstall' '/x', "`"$Msi`""
Assert (-not (Test-Path $installDir)) 'install folder removed, including updater leftovers'
Assert (-not (Test-Path $shortcut)) 'Start menu shortcut removed'
Assert (-not (Test-Path $msiKey)) 'install registration removed'
Assert (-not (Get-Autostart)) 'autostart removed'
Assert (-not ($hostKeys | Where-Object { Test-Path $_ })) 'browser host registration removed'

# Takeover of an install made by the former NSIS installer (WindowRelay-Setup.exe).
$nsisKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WindowRelay'
$nsisUninstallLink = Join-Path (Split-Path $shortcut) 'Uninstall WindowRelay.lnk'
New-Item -ItemType Directory -Force $installDir, (Split-Path $shortcut) | Out-Null
'WindowRelay-Uninstall.exe', 'PostInstaller.exe', 'PostInstaller.exe.config', 'WindowRelay.exe' |
    ForEach-Object { Set-Content (Join-Path $installDir $_) 'nsis' }
Set-Content $nsisUninstallLink 'nsis'
New-Item -Force $nsisKey | Out-Null
Set-ItemProperty $nsisKey -Name UninstallString -Value "`"$installDir\WindowRelay-Uninstall.exe`""
# Older versions registered autostart without --autostart.
Set-ItemProperty $runKey -Name WindowRelay -Value "`"$exe`""

Invoke-Msiexec 'migrate' '/i', "`"$Msi`""
Assert ((Get-Item $exe).VersionInfo.FileVersion) 'WindowRelay.exe replaced by the packaged one'
Assert (-not ('WindowRelay-Uninstall.exe', 'PostInstaller.exe', 'PostInstaller.exe.config' |
    Where-Object { Test-Path (Join-Path $installDir $_) })) 'NSIS uninstaller and PostInstaller removed'
Assert (-not (Test-Path $nsisUninstallLink)) 'NSIS uninstall shortcut removed'
Assert (-not (Test-Path $nsisKey)) 'NSIS Apps entry removed'
Assert ((Get-Autostart) -eq "`"$exe`"") 'autostart kept on migration'

Invoke-Msiexec 'uninstall-migrated' '/x', "`"$Msi`""
Assert (-not (Test-Path $installDir)) 'migrated install folder removed'
Assert (-not (Get-Autostart)) 'autostart removed after migration'

# Custom folder and an explicitly chosen language (Japanese). ProductLanguage picks the embedded
# language transform; TRANSFORMS=:<LCID> would stack on top of the one Windows already chose.
$customRoot = Join-Path ([IO.Path]::GetTempPath()) 'WindowRelay msi test'
$customDir = Join-Path $customRoot 'WindowRelay'
Remove-Item -Recurse -Force $customRoot -ErrorAction SilentlyContinue
Invoke-Msiexec 'install-custom' '/i', "`"$Msi`"", "INSTALLFOLDER=`"$customDir\`"", 'ProductLanguage=1041'
Assert (Test-Path (Join-Path $customDir 'WindowRelay.exe')) 'installed to the chosen folder'
Assert (-not (Test-Path $installDir)) 'default folder left untouched'
$registered = Get-ChildItem 'HKCU:\Software\Microsoft\Installer\Products' | ForEach-Object { Get-ItemProperty $_.PSPath } | Where-Object ProductName -eq 'WindowRelay'
Assert ($registered.Language -eq 1041) 'Japanese language transform applied'
Invoke-Msiexec 'upgrade-custom' '/i', "`"$Msi`""
Assert (Test-Path (Join-Path $customDir 'WindowRelay.exe')) 'upgrade keeps the chosen folder'
Assert (-not (Test-Path $installDir)) 'upgrade does not move to the default folder'
Set-Content (Join-Path $customDir 'WindowRelay.exe.0123.old') 'leftover'
Invoke-Msiexec 'uninstall-custom' '/x', "`"$Msi`""
Assert (-not (Test-Path $customDir)) 'chosen WindowRelay folder removed'

# A folder that is not a dedicated WindowRelay folder (scripted install) must never be swept.
$shared = Join-Path $customRoot 'Shared'
New-Item -ItemType Directory -Force $shared | Out-Null
Set-Content (Join-Path $shared 'keep.txt') 'not ours'
Invoke-Msiexec 'install-shared' '/i', "`"$Msi`"", "INSTALLFOLDER=`"$shared\`""
Invoke-Msiexec 'uninstall-shared' '/x', "`"$Msi`""
Assert (Test-Path (Join-Path $shared 'keep.txt')) 'unrelated files in a shared folder kept on uninstall'
Assert (-not (Test-Path (Join-Path $shared 'WindowRelay.exe'))) 'WindowRelay files removed from the shared folder'
Remove-Item -Recurse -Force $customRoot
