#!/bin/bash
# Posts to Discord that the MongoDB backup failed. Started by systemd (OnFailure of mongodb-backup.service), so it
# also covers a hanging dump or a container that cannot start. Never sends output of the job.
set -uo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/.." || exit 1

result=$(systemctl show --property=Result --value mongodb-backup.service)
status=$(systemctl show --property=ExecMainStatus --value mongodb-backup.service)
outcome="No new backup was stored and the existing ones were kept."
case $result:$status in
  timeout:* | exit-code:11) reason="the dump did not finish in time or was killed" ;;
  exit-code:10) reason="the container did not start or mongodump failed" ;;
  exit-code:12) reason="the dump was incomplete or empty" ;;
  exit-code:13) reason="the backup could not be written to the disk" ;;
  exit-code:14)
    reason="old backups could not be deleted"
    outcome="The new backup was stored."
    ;;
  exit-code:15) reason="another run was still active" ;;
  *) reason="the job could not start or was aborted" ;;
esac

if ! webhook=$(tr -d '[:space:]' < secrets/discordWebhook); then
  echo "MongoDB backup failed: $reason. The secret discordWebhook cannot be read, no message sent." >&2
  exit 1
fi
if [[ -z $webhook ]]; then
  echo "MongoDB backup failed: $reason. No Discord webhook is set, no message sent." >&2
  exit 0
fi

message="MongoDB backup failed on $(TZ=Europe/Berlin date '+%F %H:%M'): $reason. $outcome"
message+=" Details on the Raspberry Pi: journalctl -u mongodb-backup"
payload="{\"username\": \"The Gate Keeper\", \"content\": \"$message\"}"

# The night may have failed because the internet connection is down, so keep trying for 20 hours.
for ((attempt = 1; attempt <= ${NOTIFY_ATTEMPTS:-240}; attempt++)); do
  # The webhook URL is a secret: curl reads it from stdin and its error output is not logged.
  code=$(printf 'url = "%s"\n' "$webhook" | curl --disable --silent --max-time 30 --output /dev/null \
    --write-out '%{http_code}' --header 'Content-Type: application/json' --data "$payload" --config -)
  case $code in
    2??) exit 0 ;;
    429) ;;
    4??)
      echo "Discord rejected the failure message (HTTP $code), check the secret discordWebhook." >&2
      exit 1
      ;;
  esac
  sleep "${NOTIFY_RETRY_DELAY:-300}"
done
echo "The failure message could not be delivered to Discord." >&2
exit 1
