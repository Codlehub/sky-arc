#!/usr/bin/env bash
# Размещение сервера Sky Arc на чистом Ubuntu 24.04 (VPS): HTTPS (Caddy), изоляция systemd, ufw, обновления, копии данных.
#   bash deploy/setup.sh <домен>          первый запуск и обновление кода (повторять безопасно: данные и ключи не трогаются)
# Запускать от root из папки server. До запуска A-запись домена должна указывать на этот сервер.
set -euo pipefail
umask 077
export DEBIAN_FRONTEND=noninteractive

DOMAIN="${1:-}"
[[ "$DOMAIN" =~ ^([a-z0-9]([a-z0-9-]*[a-z0-9])?\.)+[a-z]{2,}$ ]] || { echo "Нужен домен строчными буквами: bash deploy/setup.sh game.example.com"; exit 1; }
[[ $EUID -eq 0 ]] || { echo "Запустите от root"; exit 1; }
. /etc/os-release
[[ "$ID" == ubuntu && "$VERSION_ID" == 24.04 ]] || { echo "Скрипт рассчитан на Ubuntu 24.04"; exit 1; }
SRC="$(cd "$(dirname "$0")/.." && pwd)"
[[ -f "$SRC/coop_server.js" ]] || { echo "Нет $SRC/coop_server.js"; exit 1; }

echo "== Пакеты"
apt-get update -q
apt-get install -yq curl gnupg ca-certificates ufw unattended-upgrades
install -d -m 755 /etc/apt/keyrings
curl -fsSL https://deb.nodesource.com/gpgkey/nodesource.gpg.key | gpg --dearmor --yes -o /etc/apt/keyrings/nodesource.gpg
curl -fsSL https://dl.cloudsmith.io/public/caddy/stable/gpg.key | gpg --dearmor --yes -o /etc/apt/keyrings/caddy.gpg
chmod 644 /etc/apt/keyrings/*.gpg
echo "deb [signed-by=/etc/apt/keyrings/nodesource.gpg] https://deb.nodesource.com/node_22.x nodistro main" > /etc/apt/sources.list.d/nodesource.list
echo "deb [signed-by=/etc/apt/keyrings/caddy.gpg] https://dl.cloudsmith.io/public/caddy/stable/deb/debian any-version main" > /etc/apt/sources.list.d/caddy.list
chmod 644 /etc/apt/sources.list.d/*.list
apt-get update -q
apt-get install -yq nodejs caddy

echo "== Код (только чтение, владелец root)"
id skyarc >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin skyarc
rm -rf /opt/skyarc.new
install -d -m 755 /opt/skyarc.new
install -m 644 "$SRC"/*.js "$SRC"/topup.html "$SRC"/topup.css /opt/skyarc.new/
node --check /opt/skyarc.new/coop_server.js
rm -rf /opt/skyarc.old
[[ -d /opt/skyarc ]] && mv /opt/skyarc /opt/skyarc.old
mv /opt/skyarc.new /opt/skyarc

echo "== Настройки и ключи"
install -d -m 700 /etc/skyarc
if [[ ! -f /etc/skyarc/env ]]; then
  cat > /etc/skyarc/env <<EOF
HOST=127.0.0.1
PORT=8790
DATA_DIR=/var/lib/skyarc
TRUST_PROXY=1
CORS_ORIGINS=https://$DOMAIN
ADMIN_KEY=$(openssl rand -hex 32)
# Ключ шифрования секретов входа через Google. Потеряете — вошедшие через Google не попадут в свои записи: сохраните копию отдельно.
AUTH_KEY=$(openssl rand -hex 32)
CLOUD_MAX_ACCOUNTS=20000
EVENTS_MAX_MB=16
EVENTS_KEEP_DAYS=30
# Строгий кошелёк: устройство не может само нарисовать zCoin. Покупки Google Play засчитываются только с PLAY_KEY_JSON
# и net.verifyPurchases=true в игре — включите их до начала продаж.
WALLET_STRICT=1
WALLET_EARN_DAY=100
#GOOGLE_CLIENT_IDS=
#PLAY_KEY_JSON=
#PLAY_PACKAGE=
#ZERDELI_API_URL=https://
#ZERDELI_PARTNER=
#ZERDELI_SECRET=
EOF
fi
chmod 600 /etc/skyarc/env

echo "== Служба"
cat > /etc/systemd/system/skyarc.service <<'EOF'
[Unit]
Description=Sky Arc server
After=network-online.target
Wants=network-online.target

[Service]
User=skyarc
Group=skyarc
EnvironmentFile=/etc/skyarc/env
ExecStart=/usr/bin/node --max-old-space-size=384 /opt/skyarc/coop_server.js
Restart=always
RestartSec=2
TimeoutStopSec=15
StateDirectory=skyarc
StateDirectoryMode=0700
UMask=0077
MemoryMax=700M
TasksMax=64
LimitNOFILE=8192
NoNewPrivileges=yes
ProtectSystem=strict
ProtectHome=yes
PrivateTmp=yes
PrivateDevices=yes
ProtectClock=yes
ProtectHostname=yes
ProtectKernelTunables=yes
ProtectKernelModules=yes
ProtectKernelLogs=yes
ProtectControlGroups=yes
ProtectProc=invisible
RestrictAddressFamilies=AF_INET AF_INET6 AF_UNIX AF_NETLINK
RestrictNamespaces=yes
RestrictRealtime=yes
RestrictSUIDSGID=yes
LockPersonality=yes
RemoveIPC=yes
CapabilityBoundingSet=
AmbientCapabilities=
SystemCallArchitectures=native
SystemCallFilter=@system-service
SystemCallFilter=~@privileged

[Install]
WantedBy=multi-user.target
EOF
chmod 644 /etc/systemd/system/skyarc.service

echo "== HTTPS"
cat > /etc/caddy/Caddyfile <<EOF
$DOMAIN {
	encode zstd gzip
	request_body {
		max_size 3MB
	}
	header {
		Strict-Transport-Security "max-age=31536000"
		-Server
	}
	redir / /topup 302
	reverse_proxy 127.0.0.1:8790
}
EOF
chmod 644 /etc/caddy/Caddyfile
caddy validate --config /etc/caddy/Caddyfile --adapter caddyfile >/dev/null

echo "== Копии данных: каждую ночь, 14 штук"
cat > /usr/local/sbin/skyarc-backup <<'EOF'
#!/usr/bin/env bash
set -euo pipefail
umask 077
install -d -m 700 /var/backups/skyarc
f=/var/backups/skyarc/skyarc-$(date -u +%Y%m%d-%H%M%S).tar.gz
rc=0
tar --warning=no-file-changed --exclude='events-*.jsonl' --exclude='*.tmp' -czf "$f.part" -C /var/lib skyarc || rc=$?
[[ $rc -le 1 ]] || exit $rc
mv "$f.part" "$f"
ls -1t /var/backups/skyarc/skyarc-*.tar.gz | tail -n +15 | xargs -r rm --
EOF
chmod 700 /usr/local/sbin/skyarc-backup
printf '[Unit]\nDescription=Sky Arc backup\n[Service]\nType=oneshot\nExecStart=/usr/local/sbin/skyarc-backup\n' > /etc/systemd/system/skyarc-backup.service
printf '[Unit]\nDescription=Sky Arc nightly backup\n[Timer]\nOnCalendar=*-*-* 22:30:00 UTC\nPersistent=true\n[Install]\nWantedBy=timers.target\n' > /etc/systemd/system/skyarc-backup.timer
chmod 644 /etc/systemd/system/skyarc-backup.*

echo "== Межсетевой экран, обновления, SSH"
SSH_PORT="$(sshd -T 2>/dev/null | awk '$1=="port"{print $2; exit}')"
ufw allow "${SSH_PORT:-22}/tcp" >/dev/null
ufw limit "${SSH_PORT:-22}/tcp" >/dev/null
ufw allow 80/tcp >/dev/null
ufw allow 443 >/dev/null
ufw default deny incoming >/dev/null
ufw --force enable >/dev/null
printf 'APT::Periodic::Update-Package-Lists "1";\nAPT::Periodic::Unattended-Upgrade "1";\n' > /etc/apt/apt.conf.d/20auto-upgrades
chmod 644 /etc/apt/apt.conf.d/20auto-upgrades
# вход по паролю отключается, только если ключ SSH уже есть — иначе можно потерять доступ
if [[ -s /root/.ssh/authorized_keys ]]; then
  printf 'PasswordAuthentication no\nKbdInteractiveAuthentication no\nPermitRootLogin prohibit-password\nX11Forwarding no\n' > /etc/ssh/sshd_config.d/00-skyarc.conf
  chmod 644 /etc/ssh/sshd_config.d/00-skyarc.conf
  if sshd -t; then systemctl reload ssh; else rm -f /etc/ssh/sshd_config.d/00-skyarc.conf; echo "ВНИМАНИЕ: настройки SSH не приняты"; fi
else
  echo "ВНИМАНИЕ: ключа SSH нет, вход по паролю оставлен. Добавьте ключ и запустите скрипт ещё раз."
fi

echo "== Запуск"
systemctl daemon-reload
systemctl enable -q skyarc skyarc-backup.timer caddy
systemctl restart skyarc
systemctl start skyarc-backup.timer
systemctl reload-or-restart caddy
for i in $(seq 1 15); do curl -fsS -o /dev/null http://127.0.0.1:8790/healthz 2>/dev/null && break; sleep 1; done
if ! curl -fsS -o /dev/null http://127.0.0.1:8790/healthz; then
  journalctl -u skyarc -n 30 --no-pager
  if [[ -d /opt/skyarc.old ]]; then rm -rf /opt/skyarc && mv /opt/skyarc.old /opt/skyarc && systemctl restart skyarc; echo "Возвращён прежний код"; fi
  exit 1
fi
systemd-analyze security skyarc --no-pager 2>/dev/null | tail -1 || true
for i in $(seq 1 20); do curl -fsS -o /dev/null "https://$DOMAIN/healthz" 2>/dev/null && { echo "Готово: https://$DOMAIN/topup"; exit 0; }; sleep 3; done
echo "Сервер работает, но https://$DOMAIN пока не отвечает: проверьте A-запись домена. Журнал: journalctl -u caddy -n 50"
exit 1
