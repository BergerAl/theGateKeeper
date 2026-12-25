#!/bin/bash
# Sends one result line of backup.sh to Grafana Cloud. Does nothing if secrets/grafana_otlp_auth is missing or empty.
#   send-result.sh <result line>
set -uo pipefail
export LC_ALL=C

cd "$(dirname "${BASH_SOURCE[0]}")/.." || exit 1

not_sent() {
  echo "mongodb-backup this result did not reach Grafana Cloud: $1" >&2
  exit 1
}

[[ -s secrets/grafana_otlp_auth ]] || exit 0
# Reads the same forms as the backend: UTF-8 or UTF-16, wrapped, with quotes or the text up to "Basic ".
# The same lines are in scripts/find-secrets-in-logs.sh.
auth=$(tr '\t\r\n' '   ' < secrets/grafana_otlp_auth | tr -cd ' -~' \
  | sed -E 's/%20/ /g; s/%2B/+/Ig; s/%2F/\//Ig; s/%3D/=/Ig; s/.*\bbasic +//I; s/ //g; s/^["'\'']+|["'\'']+$//g') \
  || not_sent "the secret grafana_otlp_auth cannot be read"
[[ -n $auth ]] || exit 0
[[ $auth =~ ^[A-Za-z0-9+/]+=*$ ]] || not_sent "the secret grafana_otlp_auth is broken"

# The same setting as for the backend.
endpoint=${GRAFANA_OTLP_ENDPOINT:-$(sed -n 's/^GRAFANA_OTLP_ENDPOINT=//p' .env 2> /dev/null | tail -n 1)}
# Docker Compose also allows quotes and a comment there.
endpoint=$(sed -E "s/[[:space:]]+#.*//; s/^[[:space:]\"']+|[[:space:]\"']+$//g" <<< "$endpoint")
endpoint=${endpoint:-https://otlp-gateway-prod-eu-west-4.grafana.net/otlp}
endpoint=${endpoint%/}
endpoint=${endpoint%/v1/logs}
[[ $endpoint =~ ^(https://|http://127\.0\.0\.1:) ]] || not_sent "the address is not an https address"

severity='"severityNumber":9,"severityText":"Information"'
[[ $1 == *" result=failure "* ]] && severity='"severityNumber":17,"severityText":"Error"'
text=${1//\\/\\\\}
text=${text//\"/\\\"}
now=$(date +%s%N)

# The secret reaches curl through a pipe, so it is in no argument, file or environment variable. The answer is
# not written to /dev/null, because curl then does not try again. The status is at the end of the output.
status=$(curl --disable --silent --write-out '%{http_code}' \
  --max-time 15 --retry 2 --retry-delay 5 --retry-all-errors \
  --config <(printf 'header = "Authorization: Basic %s"\n' "$auth") \
  --header 'Content-Type: application/json' --data-binary @- "$endpoint/v1/logs" << EOF | tail -c 3
{"resourceLogs":[{
  "resource":{"attributes":[
    {"key":"service.name","value":{"stringValue":"mongodb-backup"}},
    {"key":"deployment.environment.name","value":{"stringValue":"Production"}}]},
  "scopeLogs":[{"logRecords":[
    {"timeUnixNano":"$now","observedTimeUnixNano":"$now",$severity,"body":{"stringValue":"$text"}}]}]}]}
EOF
) || not_sent "curl failed with exit code $?"
[[ $status == 2?? ]] || not_sent "status $status"
