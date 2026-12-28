#!/bin/bash
# Searches one day of the logs of all services for the values in ./secrets, see README "Logs". Never prints a value.
#   sudo scripts/find-secrets-in-logs.sh [period, such as 2h]
# Exit codes: 0 = nothing found, 1 = found, 2 = something could not be searched.
set -uo pipefail
export LC_ALL=C

fail() { echo "SEARCH INCOMPLETE: $1" >&2; exit 2; }

# Reads the same forms as GrafanaConfig.cs: UTF-8 or UTF-16, wrapped, with quotes or the text up to "Basic ".
# The same lines are in mongodb-backup/send-result.sh.
grafana_value() {
  tr '\t\r\n' '   ' < "$1" | tr -cd ' -~' \
    | sed -E 's/%20/ /g; s/%2B/+/Ig; s/%2F/\//Ig; s/%3D/=/Ig; s/.*\bbasic +//I; s/ //g; s/^["'\'']+|["'\'']+$//g'
}

# The value without BOM, CR and surrounding spaces. Of the two addresses only the secret part: the token and the host.
value_of() {
  local part=
  [[ $1 == */grafana_otlp_auth ]] && { grafana_value "$1"; return; }
  [[ $1 == */discordWebhook ]] && part='s#/*$##; s#.*/##'
  [[ $1 == */mongoDbConnectionString ]] && part='s#[/?].*##'
  sed $'1s/^\xEF\xBB\xBF//; s/^[[:space:]]*//; s/[[:space:]]*$//; /^$/d; '"$part" "$1"
}

# The token inside the secret for Grafana Cloud, or nothing if it is broken.
grafana_token() { value_of secrets/grafana_otlp_auth | base64 --decode 2> /dev/null | sed -n 's/^[0-9]*:\(.\)/\1/p'; }

# search <name> <kind of pattern> <command that prints the patterns>
# The command runs again for every service, because a pipe can be read only once. No value is in a process argument.
search() {
  local service count
  for service in $services; do
    count=$("${@:3}" | grep --text --count "$2" --file=- "$logs/$service")
    (($? < 2)) || fail "the log of $service cannot be searched for $1"
    ((count == 0)) || { echo "FOUND $1 in $service: $count lines"; found=1; }
  done
}

cd "$(dirname "${BASH_SOURCE[0]}")/.." || fail "the folder of the app cannot be opened"
found=0
services=$(docker compose config --services) || fail "docker compose does not work here"
logs=$(mktemp -d) || fail "there is no room for a copy of the logs"
trap 'rm -rf "$logs"' EXIT
for service in $services; do
  [[ -n $(docker compose ps --all --quiet "$service") ]] || fail "$service has no container, or Docker does not answer"
  docker compose logs --no-color --since "${1:-24h}" "$service" > "$logs/$service" || fail "the log of $service cannot be read"
  echo "$service: $(wc -l < "$logs/$service") lines"
done
[[ -n $(find "$logs" -type f -size +0) ]] || fail "all logs are empty"

for file in secrets/*; do
  [[ -f $file && -r $file ]] || fail "$file cannot be read, use sudo"
  if value_of "$file" | grep --count . > /dev/null; then
    search "${file##*/}" --fixed-strings value_of "$file"
  else
    [[ $file == */discordWebhook || $file == */vapid_* || $file == */grafana_otlp_auth ]] || fail "$file is empty"
  fi
done
if [[ -n $(value_of secrets/grafana_otlp_auth 2> /dev/null) ]]; then
  [[ -n $(grafana_token) ]] || fail "secrets/grafana_otlp_auth is broken, so its token cannot be searched"
  search "the token in grafana_otlp_auth" --fixed-strings grafana_token
fi
search "a login token" --extended-regexp echo 'eyJ[A-Za-z0-9_-]+\.[A-Za-z0-9_-]+\.[A-Za-z0-9_-]'
((found)) && exit 1
echo "No secrets found"
