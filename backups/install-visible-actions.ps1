$ErrorActionPreference = 'Stop'
$src = Split-Path $PSScriptRoot
$data = "$env:LOCALAPPDATA\FocusDock"
$app = "$data\App"
$backup = "$PSScriptRoot\installed-before-visible-actions"
if (-not (Test-Path $backup)) {
  Copy-Item -Recurse $app "$backup\App"
  New-Item -ItemType Directory -Force "$backup\data" | Out-Null
  Copy-Item "$data\*.json" "$backup\data"
}
Get-Process FocusDock -ErrorAction SilentlyContinue | Where-Object Path -eq "$app\FocusDock.exe" | ForEach-Object { $_ | Stop-Process -Force; $_.WaitForExit(10000) | Out-Null }
Copy-Item -Recurse -Force "$src\publish\*" $app
Start-Process "$app\FocusDock.exe" -WorkingDirectory $app
Start-Sleep -Seconds 6
$p = Get-Process FocusDock -ErrorAction SilentlyContinue
$same = (Get-FileHash "$app\FocusDock.dll").Hash -eq (Get-FileHash "$src\publish\FocusDock.dll").Hash
"INSTALL-DONE running=$([bool]$p) id=$($p.Id) newBuild=$same tasksBefore=$((Get-Content "$backup\data\tasks.json" -Raw | ConvertFrom-Json).Count) tasksNow=$((Get-Content "$data\tasks.json" -Raw | ConvertFrom-Json).Count)"
Get-ChildItem "$data\*.json" | ForEach-Object { "$($_.Name) $($_.LastWriteTime.ToString('HH:mm:ss'))" }
"now $(Get-Date -Format HH:mm:ss)"
