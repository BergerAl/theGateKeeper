#!/bin/bash
# Runs in the mongodb-restore-test container: restores the backup from stdin into an empty MongoDB in this
# container, under another database name, and prints the number of documents per collection.
set -euo pipefail

if ! mongod --dbpath /data/db --bind_ip 127.0.0.1 --logpath /tmp/mongod.log --fork > /dev/null; then
  tail -n 20 /tmp/mongod.log >&2 || true
  echo "MongoDB did not start in the test container, see README \"Restore test\"" >&2
  exit 1
fi

gzip -dc | mongorestore --host=127.0.0.1 --archive --stopOnError \
  --nsInclude='gateKeeper.*' --nsFrom='gateKeeper.*' --nsTo='gateKeeper_restore_test.*'

mongosh --quiet --host 127.0.0.1 gateKeeper_restore_test --eval '
  const names = db.getCollectionNames().sort();
  if (names.length === 0) { print("Nothing was restored"); quit(1); }
  names.forEach(name => print(name + ": " + db.getCollection(name).countDocuments() + " documents"));'
