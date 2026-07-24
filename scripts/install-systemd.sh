#!/usr/bin/env bash
set -euo pipefail

if [[ "${EUID}" -ne 0 ]]; then
  echo "Run as root: sudo $0" >&2
  exit 1
fi

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
INSTALL_DIR="/opt/file-integrity-monitor"
CONFIG_DIR="/etc/fim"
CONFIG_PATH="$CONFIG_DIR/fimconfig.json"
STATE_DIR="/var/lib/fim"
SERVICE_PATH="/etc/systemd/system/fim.service"
PUBLISH_DIR="$ROOT/publish/linux-x64"

mkdir -p "$PUBLISH_DIR" "$INSTALL_DIR" "$CONFIG_DIR" "$STATE_DIR"
dotnet publish "$ROOT/src/Fim/Fim.csproj" -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false \
  -o "$PUBLISH_DIR"
cp -a "$PUBLISH_DIR/." "$INSTALL_DIR/"
chmod 0755 "$INSTALL_DIR/fim"

if [[ ! -f "$CONFIG_PATH" ]]; then
  cp "$ROOT/config/fimconfig.linux.json" "$CONFIG_PATH"
  chmod 0600 "$CONFIG_PATH"
  echo "Created $CONFIG_PATH. Review targets before establishing the baseline."
fi

chmod 0700 "$STATE_DIR"

cat > "$SERVICE_PATH" <<SERVICE
[Unit]
Description=File Integrity Monitor
After=local-fs.target

[Service]
Type=simple
ExecStart=$INSTALL_DIR/fim watch --config $CONFIG_PATH
Restart=on-failure
RestartSec=5s
User=root
Group=root
UMask=0077
NoNewPrivileges=true
PrivateTmp=true
PrivateDevices=true
ProtectSystem=strict
ProtectHome=true
ProtectKernelTunables=true
ProtectKernelModules=true
ProtectControlGroups=true
RestrictSUIDSGID=true
LockPersonality=true
ReadWritePaths=$STATE_DIR

[Install]
WantedBy=multi-user.target
SERVICE

systemctl daemon-reload
systemctl enable fim.service

echo "Installed $INSTALL_DIR/fim and fim.service."
echo "Review $CONFIG_PATH, then create the baseline:"
echo "  sudo $INSTALL_DIR/fim init --config $CONFIG_PATH"
echo "Then start: sudo systemctl start fim"
