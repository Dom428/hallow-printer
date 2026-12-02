# Hallow Printer's own uninstaller (run from Windows Settings > Apps, or directly). Your printers stay as they are.
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Hallow Printer'
Add-Type -AssemblyName System.Windows.Forms
$keep = [System.Windows.Forms.MessageBox]::Show("Uninstall Hallow Printer?`n`nKeep its settings (in %APPDATA%\HallowPrinter)? Your saved scans are never removed.`n`nYes = keep them, No = remove them too.", 'Uninstall Hallow Printer', 'YesNoCancel', 'Question')
if ($keep -eq 'Cancel') { return }
$exe = Join-Path $dest 'HallowPrinter.exe'
if ((Get-Process HallowPrinter -ErrorAction SilentlyContinue) -and (Test-Path $exe)) {
    $r = & $exe --cmd quit
    if ($r -like 'error busy*') { [System.Windows.Forms.MessageBox]::Show('Hallow Printer is fixing a printer or scanning right now. Try again when it has finished.', 'Hallow Printer') | Out-Null; return }
    Start-Sleep -Seconds 2
}
Get-Process HallowPrinter -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe } | Stop-Process -Force
Start-Sleep -Milliseconds 600
foreach ($dir in [Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop')) { Remove-Item (Join-Path $dir 'Hallow Printer.lnk') -ErrorAction SilentlyContinue }
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\HallowPrinter' -Recurse -ErrorAction SilentlyContinue
Remove-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'HallowPrinter' -ErrorAction SilentlyContinue   # if Hallow Setup added tray start
if ($keep -eq 'No') { Remove-Item (Join-Path $env:APPDATA 'HallowPrinter') -Recurse -Force -ErrorAction SilentlyContinue }   # settings, status.json, crash reports (never the saved scans)
# the folder holds this script, so remove it a moment after we exit
Start-Process cmd.exe -ArgumentList "/c timeout /t 2 /nobreak >nul & rmdir /s /q `"$dest`"" -WindowStyle Hidden
[System.Windows.Forms.MessageBox]::Show('Hallow Printer is uninstalled.', 'Hallow Printer') | Out-Null
