#!/bin/bash
# Runs in the mongodb-backup container: dumps the gateKeeper database, compressed, to stdout.
set -uo pipefail
export LC_ALL=C

secrets_dir=${SECRETS_DIR:-/run/secrets}

read_secret() {
  local value
  if ! value=$(cat "$secrets_dir/$1" 2>/dev/null); then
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

percent_encode() {
  local value=$1 char code i
  for ((i = 0; i < ${#value}; i++)); do
    char=${value:i:1}
    case $char in
      [a-zA-Z0-9._~-]) printf '%s' "$char" ;;
      *)
        printf -v code '%d' "'$char"
        printf '%%%02X' "$((code & 255))"
        ;;
    esac
  done
}

# mongodump can repeat the connection string in an error.
redact() {
  local line value
  sed --unbuffered -E 's#://[^[:space:]]*@#://***@#g' | while IFS= read -r line || [[ -n $line ]]; do
    for value in "$password" "$encoded_password" "$user" "$encoded_user"; do
      line=${line//"$value"/***}
    done
    printf '%s\n' "$line"
  done
}

connection=$(read_secret mongoDbConnectionString) || exit 1
user=$(read_secret mongoDbBackupUser) || exit 1
password=$(read_secret mongoDbBackupPassword) || exit 1
encoded_user=$(percent_encode "$user")
encoded_password=$(percent_encode "$password")

# The secret holds the host, optionally followed by "/database" and "?options".
host=${connection%%[/?]*}
options=
if [[ $connection == *\?* ]]; then
  options="?${connection#*\?}"
fi
uri="mongodb+srv://$encoded_user:$encoded_password@$host/gateKeeper$options"

# The connection string reaches mongodump through a pipe, so it is in no argument, file or environment variable.
{
  mongodump --config=<(printf 'uri: "%s"\n' "$uri") --archive 2>&1 >&3 3>&- | redact >&2
} 3>&1 | gzip
