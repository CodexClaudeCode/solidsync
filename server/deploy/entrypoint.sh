#!/bin/sh
# Starts the server, plus an off-site backup every 6 hours when the R2 secrets are set.
# Backups only ever ADD files: `rclone copy` never deletes at the destination, blobs are immutable (named by their SHA-256),
# and each database snapshot has its own timestamped name, so nothing in the bucket is ever overwritten or removed.
DATA="${SOLIDSYNC_DATA:-/data}"

backup() {
  stamp=$(date -u +%Y%m%d-%H%M%S)
  mkdir -p "$DATA/backups"
  node deploy/snapshot.mjs "$DATA/backups/db-$stamp.db" || return 1
  rclone copy "$DATA/blobs" "r2:$R2_BUCKET/blobs" --immutable --transfers 4 || return 1
  rclone copy "$DATA/backups/db-$stamp.db" "r2:$R2_BUCKET/db" || return 1
  rm -f "$DATA/backups/db-$stamp.db"
  echo "backup $stamp done"
}

if [ -n "$R2_BUCKET" ] && [ -n "$RCLONE_CONFIG_R2_ACCESS_KEY_ID" ]; then
  (
    sleep 60
    while true; do
      backup || echo "backup FAILED, will retry in 6 hours"
      sleep 21600
    done
  ) &
else
  echo "R2 backup is not configured (set R2_BUCKET and the RCLONE_CONFIG_R2_* secrets)"
fi

exec node src/index.js
