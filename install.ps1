# weeky-notes installation and startup registration script
$AppName = "weeky-notes"
$InstallDir = Join-Path (Join-Path $env:LOCALAPPDATA $AppName) "app"
$PublishDir = "C:\Users\Phil\Documents\GitHub\weeky-notes\bin\Release\net10.0\win-x64\publish"

Write-Host "Terminating running instances of $AppName..." -ForegroundColor Cyan
Stop-Process -Name $AppName -Force -ErrorAction SilentlyContinue

Write-Host "Copying binaries to installation directory: $InstallDir" -ForegroundColor Cyan
if (Test-Path $InstallDir) {
    Remove-Item -Recurse -Force $InstallDir -ErrorAction SilentlyContinue
}
New-Item -ItemType Directory -Force -Path $InstallDir | Out-Null
Copy-Item "$PublishDir\*" $InstallDir -Recurse -Force

# Create Desktop Shortcut
Write-Host "Creating Desktop shortcut..." -ForegroundColor Cyan
$WScriptShell = New-Object -ComObject WScript.Shell
$DesktopPath = [System.Environment]::GetFolderPath("Desktop")
$Shortcut = $WScriptShell.CreateShortcut((Join-Path $DesktopPath "$AppName.lnk"))
$Shortcut.TargetPath = Join-Path $InstallDir "$AppName.exe"
$Shortcut.WorkingDirectory = $InstallDir
$Shortcut.Description = "Lightweight offline note-taking app"
$Shortcut.Save()

# Create Startup Folder Shortcut (starts application on user login)
Write-Host "Creating Startup folder shortcut..." -ForegroundColor Cyan
$StartupPath = [System.Environment]::GetFolderPath("Startup")
$StartupShortcut = $WScriptShell.CreateShortcut((Join-Path $StartupPath "$AppName.lnk"))
$StartupShortcut.TargetPath = Join-Path $InstallDir "$AppName.exe"
$StartupShortcut.WorkingDirectory = $InstallDir
$StartupShortcut.Description = "Starts weeky-notes on system boot"
$StartupShortcut.Save()

Write-Host "--------------------------------------------------" -ForegroundColor Green
Write-Host "Installation completed successfully!" -ForegroundColor Green
Write-Host "1. App files installed to: $InstallDir" -ForegroundColor Green
Write-Host "2. Desktop shortcut created." -ForegroundColor Green
Write-Host "3. Registered to run at startup." -ForegroundColor Green
Write-Host "--------------------------------------------------" -ForegroundColor Green
