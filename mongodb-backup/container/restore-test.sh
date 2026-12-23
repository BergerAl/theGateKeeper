#!/bin/bash
# Runs in the mongodb-restore-test container: restores a backup into an empty MongoDB in this container, under
# another database name, and prints the number of documents per collection.
# Argument: file name in backups/mongodb, by default the newest backup.
set -euo pipefail

backups_dir=${BACKUPS_DIR:-/backups}

name=${1:-$(find "$backups_dir" -maxdepth 1 -type f -name 'gateKeeper-*.archive.gz' -printf '%f\n' | sort | tail -n 1)}
if [[ -z $name || ! -f $backups_dir/$name ]]; then
  echo "No backup ${name:-found} in backups/mongodb" >&2
  exit 1
fi

if ! mongod --dbpath /data/db --bind_ip 127.0.0.1 --logpath /tmp/mongod.log --fork > /dev/null; then
  tail -n 20 /tmp/mongod.log >&2 || true
  echo "MongoDB did not start in the test container, see mongodb-backup/README.md" >&2
  exit 1
fi

echo "Restoring $name into the test container"
gzip -dc "$backups_dir/$name" | mongorestore --host=127.0.0.1 --archive --stopOnError \
  --nsInclude='gateKeeper.*' --nsFrom='gateKeeper.*' --nsTo='gateKeeper_restore_test.*'

mongosh --quiet --host 127.0.0.1 gateKeeper_restore_test --eval '
  const names = db.getCollectionNames().sort();
  if (names.length === 0) { print("Nothing was restored"); quit(1); }
  names.forEach(name => print(name + ": " + db.getCollection(name).countDocuments() + " documents"));'
echo "Restore test passed"
