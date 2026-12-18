# Сервер Sky Arc на этом ноутбуке: node server/coop_server.js + временный туннель Cloudflare (https://….trycloudflare.com).
# Запуск: правый щелчок → «Выполнить с помощью PowerShell» (или «Запустить сервер.bat» рядом).
# Оба процесса работают в фоне и после закрытия окна; остановка — stop.ps1. Адрес туннеля новый при каждом запуске:
# он пишется в server/data/address.txt, а игре его сообщает -SetGame (правит data/systems.json → net.url и net.api).
param([switch]$SetGame)
$ErrorActionPreference = 'Stop'
$server = Split-Path $PSScriptRoot -Parent
$root = Split-Path $server -Parent
$data = Join-Path $server 'data'
New-Item -ItemType Directory -Force $data | Out-Null
$cf = (Get-ChildItem "C:\Program Files*\cloudflared\cloudflared.exe" -ErrorAction SilentlyContinue | Select-Object -First 1).FullName
if (-not $cf) { throw 'Нет cloudflared: winget install Cloudflare.cloudflared' }

# прежние процессы этого сервера — остановить
& (Join-Path $PSScriptRoot 'stop.ps1') -Quiet

# ключ сводки /api/stats — один раз, хранится только здесь
$keys = Join-Path $data 'laptop_keys.txt'
if (-not (Test-Path $keys)) {
  $b = New-Object byte[] 24; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b)
  "ADMIN_KEY=" + [Convert]::ToBase64String($b).TrimEnd('=').Replace('+', '-').Replace('/', '_') | Set-Content -Encoding ascii $keys
}
$admin = (@(Get-Content $keys) -match '^ADMIN_KEY=')[0].Substring(10)

# сервер: только для туннеля (127.0.0.1), адрес игрока — из заголовка прокси
$env:HOST = '127.0.0.1'; $env:PORT = '8790'; $env:CORS_ORIGINS = 'https://localhost'; $env:TRUST_PROXY = '1'; $env:DATA_DIR = $data; $env:ADMIN_KEY = $admin
$node = (Get-Command node).Source
Start-Process $node -ArgumentList "`"$server\coop_server.js`"" -WorkingDirectory $server -WindowStyle Hidden `
  -RedirectStandardOutput (Join-Path $data 'server.log') -RedirectStandardError (Join-Path $data 'server.err.log')
for ($i = 0; $i -lt 30; $i++) { Start-Sleep -Milliseconds 300; try { if ((Invoke-WebRequest 'http://127.0.0.1:8790/healthz' -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200) { break } } catch {} }

# туннель: адрес появляется в его журнале
$log = Join-Path $data 'tunnel.log'; Remove-Item $log -ErrorAction SilentlyContinue
Start-Process $cf -ArgumentList 'tunnel', '--no-autoupdate', '--url', 'http://127.0.0.1:8790', '--logfile', "`"$log`"" -WindowStyle Hidden
$url = $null
for ($i = 0; $i -lt 60 -and -not $url; $i++) {
  Start-Sleep -Milliseconds 500
  if (Test-Path $log) { $m = Select-String -Path $log -Pattern 'https://[a-z0-9-]+\.trycloudflare\.com' | Select-Object -First 1; if ($m) { $url = $m.Matches[0].Value } }
}
if (-not $url) { throw 'Туннель не дал адрес — см. server/data/tunnel.log' }
Set-Content -Encoding utf8 (Join-Path $data 'address.txt') $url
Write-Host "Сервер Sky Arc работает: $url"

if ($SetGame) {
  $p = Join-Path $root 'data\systems.json'
  $s = [IO.File]::ReadAllText($p)
  $s = [regex]::Replace($s, '"url": "[^"]*"', '"url": "' + $url + '"', 1)
  $s = [regex]::Replace($s, '"api": "[^"]*"', '"api": "' + $url + '"', 1)
  [IO.File]::WriteAllText($p, $s, (New-Object Text.UTF8Encoding($true)))
  Write-Host 'Адрес записан в data/systems.json (net.url, net.api). Дальше — pack_data и сборка APK.'
}
