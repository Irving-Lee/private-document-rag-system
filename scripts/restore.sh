#!/usr/bin/env bash
# Vault restore (docs/backup-restore.md).
#
# Usage: VAULT_CONNECTION=... BACKUP_PASSPHRASE=... STORAGE_DIR=... scripts/restore.sh <vault-<stamp>.dump.enc>
#
# 1. Verifies the SHA-256 manifest when vault-<stamp>.sha256 is next to the backup.
# 2. Stops the API yourself first, then restores into the database named in VAULT_CONNECTION.
#    The database must be empty (use a fresh one, or drop/recreate it).
# 3. Restores the originals archive into STORAGE_DIR when it exists.
set -euo pipefail
umask 077

backup="${1:?Usage: restore.sh <vault-<stamp>.dump.enc>}"
: "${VAULT_CONNECTION:?Set VAULT_CONNECTION}"
: "${BACKUP_PASSPHRASE:?Set BACKUP_PASSPHRASE}"

ITERATIONS="${PBKDF2_ITERATIONS:-200000}"
manifest="${backup%.dump.enc}.sha256"
originals="${backup%.dump.enc}.originals.tgz.enc"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

if [ -f "$manifest" ]; then
  (cd "$(dirname "$backup")" && sha256sum -c "$(basename "$manifest")")
else
  echo "warning: no manifest next to $backup; skipping integrity check" >&2
fi

conn_db=""; conn_user=""; conn_pass=""; conn_host=""; conn_port=""
IFS=';' read -ra parts <<< "$VAULT_CONNECTION"
for part in "${parts[@]}"; do
  key="${part%%=*}"; value="${part#*=}"
  key="$(echo "$key" | tr -d ' ' | tr '[:upper:]' '[:lower:]')"
  case "$key" in
    host) conn_host="$value" ;;
    port) conn_port="$value" ;;
    database|initialcatalog) conn_db="$value" ;;
    username) conn_user="$value" ;;
    password) conn_pass="$value" ;;
  esac
done
[ -n "$conn_db" ] && [ -n "$conn_user" ] || { echo "VAULT_CONNECTION needs Database and Username" >&2; exit 2; }

# 1. Database: decrypt to a private temp file, restore.
openssl enc -d -aes-256-cbc -pbkdf2 -iter "$ITERATIONS" -pass env:BACKUP_PASSPHRASE -in "$backup" -out "$tmp/vault.dump"
PGPASSWORD="$conn_pass" pg_restore -h "${conn_host:-localhost}" -p "${conn_port:-5432}" -U "$conn_user" -d "$conn_db" \
  --no-owner --no-privileges --exit-on-error "$tmp/vault.dump"

# 2. Originals.
if [ -f "$originals" ] && [ -n "${STORAGE_DIR:-}" ]; then
  mkdir -p "$STORAGE_DIR"
  if [ -n "$(ls -A "$STORAGE_DIR" 2>/dev/null)" ]; then
    echo "STORAGE_DIR $STORAGE_DIR is not empty; restore the originals manually after checking it" >&2
  else
    openssl enc -d -aes-256-cbc -pbkdf2 -iter "$ITERATIONS" -pass env:BACKUP_PASSPHRASE -in "$originals" -out "$tmp/originals.tgz"
    tar -C "$STORAGE_DIR" -xzf "$tmp/originals.tgz"
    echo "Originals restored to $STORAGE_DIR"
  fi
fi

echo "Database $conn_db restored. Start the API; migrations are already at the backed-up version."
