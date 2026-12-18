# Остановить сервер Sky Arc на ноутбуке: процессы node coop_server.js и туннель cloudflared, запущенные start.ps1.
param([switch]$Quiet)
$n = 0
Get-CimInstance Win32_Process -Filter "Name='node.exe' OR Name='cloudflared.exe'" | Where-Object {
  $_.CommandLine -match 'coop_server\.js' -or ($_.Name -eq 'cloudflared.exe' -and $_.CommandLine -match '127\.0\.0\.1:8790')
} | ForEach-Object { Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue; $n++ }
if (-not $Quiet) { Write-Host ("Остановлено процессов: " + $n) }
