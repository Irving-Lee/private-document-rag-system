#!/usr/bin/env bash
# Vault encrypted backup (Vault spec §11 "Backups: encrypted backup of the originals and database").
#
# Writes two AES-256 (PBKDF2, 200k iterations) encrypted files into $BACKUP_DIR:
#   vault-<timestamp>.dump.enc       custom-format pg_dump of the database
#   vault-<timestamp>.originals.tgz.enc  stored originals (already encrypted at rest; encrypted again)
# plus vault-<timestamp>.sha256 for integrity checks.
#
# Requires: pg_dump/pg_restore (PostgreSQL 16 client), openssl, tar. On Windows use WSL or Git Bash.
# See docs/backup-restore.md.
set -euo pipefail
umask 077

: "${VAULT_CONNECTION:?Set VAULT_CONNECTION, e.g. Host=localhost;Port=5433;Database=private_rag;Username=appuser;Password=...}"
: "${BACKUP_PASSPHRASE:?Set BACKUP_PASSPHRASE (keep it separate from the backup files)}"
: "${STORAGE_DIR:?Set STORAGE_DIR to the DocumentStorage:BasePath folder, e.g. backend/src/PrivateRag.Api/storage/documents}"

BACKUP_DIR="${BACKUP_DIR:-./backups}"
ITERATIONS="${PBKDF2_ITERATIONS:-200000}"
mkdir -p "$BACKUP_DIR"
stamp="$(date -u +%Y%m%dT%H%M%SZ)"
dump="$BACKUP_DIR/vault-$stamp.dump.enc"
originals="$BACKUP_DIR/vault-$stamp.originals.tgz.enc"
tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

# Parse the Npgsql-style connection string into libpq variables.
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

# 1. Database dump, streamed straight into the cipher (no plaintext dump on disk).
PGPASSWORD="$conn_pass" pg_dump -h "${conn_host:-localhost}" -p "${conn_port:-5432}" -U "$conn_user" -d "$conn_db" -Fc \
  | openssl enc -aes-256-cbc -pbkdf2 -iter "$ITERATIONS" -salt -pass env:BACKUP_PASSPHRASE -out "$dump.partial"
mv "$dump.partial" "$dump"

# 2. Originals (already encrypted at rest by Vault; tar + encrypt again so file names stay private).
if [ -d "$STORAGE_DIR" ]; then
  tar -C "$STORAGE_DIR" -czf "$tmp/originals.tgz" .
  openssl enc -aes-256-cbc -pbkdf2 -iter "$ITERATIONS" -salt -pass env:BACKUP_PASSPHRASE -in "$tmp/originals.tgz" -out "$originals.partial"
  mv "$originals.partial" "$originals"
else
  echo "warning: STORAGE_DIR $STORAGE_DIR not found; database only" >&2
fi

# 3. Integrity manifest.
(cd "$BACKUP_DIR" && sha256sum "$(basename "$dump")" > "vault-$stamp.sha256" \
  && { [ -f "$originals" ] && sha256sum "$(basename "$originals")" >> "vault-$stamp.sha256" || true; })

echo "Backup written to $BACKUP_DIR (vault-$stamp.*). Store the passphrase separately from the backups."
