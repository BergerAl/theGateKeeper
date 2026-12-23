#!/bin/bash
# Runs in the mongodb-backup container: dumps the gateKeeper database, compressed, to stdout.
set -uo pipefail
export LC_ALL=C

secrets_dir=${SECRETS_DIR:-/run/secrets}

readonly BAD_SECRET=64

read_secret() {
  local value
  if ! value=$(cat "$secrets_dir/$1" 2> /dev/null); then
    echo "Secret $1 cannot be read, see README \"File permissions\"" >&2
    return 1
  fi
  value=${value#"${value%%[![:space:]]*}"}
  value=${value%"${value##*[![:space:]]}"}
  if [[ -z $value ]]; then
    echo "Secret $1 is empty" >&2
    return 1
  fi
  printf '%s' "$value"
}

# Any other character could change the meaning of the connection string.
require_letters_and_digits() {
  if [[ $2 =~ [^a-zA-Z0-9] ]]; then
    echo "Secret $1 may only contain letters and digits" >&2
    return 1
  fi
}

# mongodump can repeat the connection string in an error.
redact() {
  local line
  sed --unbuffered -E 's#://[^[:space:]]*@#://***@#g' | while IFS= read -r line || [[ -n $line ]]; do
    line=${line//"$password"/***}
    printf '%s\n' "${line//"$user"/***}"
  done
}

connection=$(read_secret mongoDbConnectionString) || exit "$BAD_SECRET"
user=$(read_secret mongoDbBackupUser) || exit "$BAD_SECRET"
password=$(read_secret mongoDbBackupPassword) || exit "$BAD_SECRET"
require_letters_and_digits mongoDbBackupUser "$user" || exit "$BAD_SECRET"
require_letters_and_digits mongoDbBackupPassword "$password" || exit "$BAD_SECRET"

# The secret holds the host, optionally followed by "/database" and "?options".
host=${connection%%[/?]*}
options=
if [[ $connection == *\?* ]]; then
  options="?${connection#*\?}"
fi
uri="mongodb+srv://$user:$password@$host/gateKeeper$options"

# The connection string reaches mongodump through a pipe, so it is in no argument, file or environment variable.
{
  mongodump --config=<(printf 'uri: "%s"\n' "$uri") --archive 2>&1 >&3 3>&- | redact >&2
} 3>&1 | gzip
