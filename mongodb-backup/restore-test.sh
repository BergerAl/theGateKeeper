#!/bin/bash
# Restores a backup into a throwaway MongoDB container, never into Atlas. See README "Restore test".
# Usage: restore-test.sh [backup file], by default the newest one in backups/mongodb.
set -euo pipefail

backup=${1:-}
if [[ -n $backup ]]; then
  backup=$(realpath -- "$backup")
fi
cd "$(dirname "${BASH_SOURCE[0]}")/.."
if [[ -z $backup ]]; then
  backup=$(find backups/mongodb -maxdepth 1 -type f -name 'gateKeeper-*.archive.gz' | sort | tail -n 1)
fi
if [[ ! -r $backup ]]; then
  echo "No readable backup found" >&2
  exit 1
fi

echo "Restoring $backup into a test container"
docker compose -f docker-compose.backup.yml run --rm -T mongodb-restore-test < "$backup"
echo "Restore test passed. Compare the numbers with the collections in Atlas."
