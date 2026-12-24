$ErrorActionPreference = 'Stop'
$app = "$env:LOCALAPPDATA\FocusDock\App"
$backup = "$env:LOCALAPPDATA\FocusDock\App-before-Sync-$(Get-Date -Format yyyyMMddHHmmss)"
Copy-Item -Recurse $app $backup
Get-Process FocusDock -ErrorAction SilentlyContinue | Where-Object Path -eq "$app\FocusDock.exe" | ForEach-Object { $_ | Stop-Process -Force; $_.WaitForExit(10000) | Out-Null }
Copy-Item -Recurse -Force "$PSScriptRoot\..\publish\*" $app
Start-Process "$app\FocusDock.exe" -WorkingDirectory $app
Start-Sleep -Seconds 5
$running = Get-Process FocusDock -ErrorAction SilentlyContinue
$same = (Get-FileHash "$app\FocusDock.dll").Hash -eq (Get-FileHash "$PSScriptRoot\..\publish\FocusDock.dll").Hash
"INSTALL-DONE running=$([bool]$running) newBuild=$same path=$($running.Path) backup=$backup"
