#!/bin/bash
# Nightly MongoDB backup, run on the host as root by mongodb-backup.service. See README "MongoDB backup".
# notify-failure.sh translates the exit codes into the failure message.
set -uo pipefail
umask 077
export LC_ALL=C

readonly DUMP_FAILED=10 TIMED_OUT=11 INVALID_ARCHIVE=12 NOT_STORED=13 CLEANUP_FAILED=14 LOCKED=15

cd "$(dirname "${BASH_SOURCE[0]}")/.." || exit 1
backup_dir=backups/mongodb
partial=$backup_dir/.gateKeeper.partial
container=thegatekeeper-mongodb-backup

log() {
  echo "MongoDB backup: $1" >&2
}

fail() {
  log "$2"
  exit "$1"
}

clean_up() {
  rm -f -- "${partial:?}"
  timeout --kill-after=10s 60s docker rm --force "$container" > /dev/null 2>&1 9>&-
}

# Complete gzip file, magic number of a mongodump archive, and at least one collection of the gateKeeper database
# (dumping an empty or misspelled database is no error for mongodump).
is_valid_archive() {
  gzip -t "$1" \
    && [[ $(gzip -dc "$1" 2> /dev/null | head -c 4 | od -An -tx1 | tr -d ' \n') == 6de29981 ]] \
    && (($(gzip -dc "$1" | grep -acP '\x02db\x00\x0b\x00\x00\x00gateKeeper\x00') > 0))
}

# Keeps the newest three backups and the newest three from a Sunday; one file can be both.
# Counts existing files, not calendar days, so missing nights never shrink the history.
delete_old_backups() {
  local today=$1 name day nights=0 sundays=0 keep result=0
  while IFS= read -r name; do
    [[ $name =~ ^gateKeeper-([0-9]{4}-[0-9]{2}-[0-9]{2})\.archive\.gz$ ]] || continue
    day=${BASH_REMATCH[1]}
    if [[ $day > $today ]]; then
      log "$name is dated in the future and is left alone"
      continue
    fi
    keep=false
    if ((nights < 3)); then
      nights=$((nights + 1))
      keep=true
    fi
    if ((sundays < 3)) && [[ $(date -u -d "$day" +%u) == 7 ]]; then
      sundays=$((sundays + 1))
      keep=true
    fi
    if [[ $keep == false ]]; then
      if rm -f -- "${backup_dir:?}/${name:?}"; then
        log "deleted $name"
      else
        result=1
      fi
    fi
  done < <(find "$backup_dir" -maxdepth 1 -type f -printf '%f\n' | sort -r)
  return "$result"
}

install -d -m 700 "$backup_dir" || fail "$NOT_STORED" "cannot create $backup_dir"
exec 9> "$backup_dir/.lock" || fail "$NOT_STORED" "cannot write to $backup_dir"
flock --wait "${MONGODB_BACKUP_LOCK_WAIT:-2700}" 9 || fail "$LOCKED" "another run is still active"

trap clean_up EXIT
trap 'exit 143' HUP INT TERM
# Left over when the last run was killed or the power failed.
clean_up

today=$(TZ=Europe/Berlin date +%F)
backup=$backup_dir/gateKeeper-$today.archive.gz

timeout --kill-after=30s "${MONGODB_BACKUP_TIMEOUT:-30m}" \
  docker compose -f docker-compose.backup.yml run --rm -T --name "$container" mongodb-backup \
  < /dev/null > "$partial" 9>&-
status=$?
case $status in
  0) ;;
  124 | 137) fail "$TIMED_OUT" "the dump did not finish in time or was killed" ;;
  *) fail "$DUMP_FAILED" "the container did not start or mongodump failed (exit code $status)" ;;
esac

is_valid_archive "$partial" || fail "$INVALID_ARCHIVE" "the dump is not a complete archive of the gateKeeper database"

{ sync "$partial" && mv -fT "$partial" "$backup" && sync "$backup_dir"; } \
  || fail "$NOT_STORED" "cannot store $backup"
log "stored $backup ($(stat -c %s "$backup") bytes)"

delete_old_backups "$today" || fail "$CLEANUP_FAILED" "old backups could not be deleted"
