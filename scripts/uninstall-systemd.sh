#!/usr/bin/env bash
set -euo pipefail

if [[ "${EUID}" -ne 0 ]]; then
  echo "Run as root: sudo $0" >&2
  exit 1
fi

systemctl disable --now fim.service 2>/dev/null || true
rm -f /etc/systemd/system/fim.service
rm -rf /opt/file-integrity-monitor
systemctl daemon-reload

echo "Service and executable removed. /etc/fim and /var/lib/fim were preserved."
