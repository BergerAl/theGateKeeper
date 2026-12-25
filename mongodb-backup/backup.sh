#!/bin/bash
# Nightly MongoDB backup, run on the host as root by mongodb-backup.service. See mongodb-backup/README.md.
# Every run ends with one line "mongodb-backup result=<success|skipped|failure> stored=<yes|no> ...", which also goes to
# Grafana Cloud. Only a problem with that is logged after it.
# Exit codes: 1 = there is no good backup of today, 2 = there is one, but something else needs attention.
set -uo pipefail
umask 077
export LC_ALL=C

cd "$(dirname "${BASH_SOURCE[0]}")/.." || exit 1
backup_dir=backups/mongodb
partial=$backup_dir/.gateKeeper.partial
container=thegatekeeper-mongodb-backup
stored=no
exit_code=1

# The backup is over at this point: whatever happens while sending changes neither its files nor the exit code.
report() {
  # Not '', which the programs started here would inherit: the time limit could then not stop them.
  trap : HUP INT TERM
  echo "mongodb-backup $1" >&2
  timeout --kill-after=5s "${GRAFANA_TIMEOUT:-60s}" bash mongodb-backup/send-result.sh "mongodb-backup $1" < /dev/null 9>&-
  # For example when Grafana Cloud asks to wait longer before the next try.
  case $? in
    124 | 137) echo "mongodb-backup this result did not reach Grafana Cloud: no answer in time" >&2 ;;
  esac
}

fail() {
  report "result=failure stored=$stored reason=\"$1\""
  exit "$exit_code"
}

clean_up() {
  rm -f -- "${partial:?}"
  timeout --kill-after=10s 60s docker rm --force --volumes "$container" > /dev/null 2>&1 9>&-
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
  local name day nights=0 sundays=0 keep result=0
  while IFS= read -r name; do
    [[ $name =~ ^gateKeeper-([0-9]{4}-[0-9]{2}-[0-9]{2})\.archive\.gz$ ]] || continue
    day=${BASH_REMATCH[1]}
    if [[ $day > $today ]]; then
      echo "mongodb-backup ignored file=$name, it is dated in the future" >&2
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
        echo "mongodb-backup deleted file=$name" >&2
      else
        result=1
      fi
    fi
  done < <(find "$backup_dir" -maxdepth 1 -type f -printf '%f\n' | sort -r)
  return "$result"
}

# A sudden loss of data must not push the last good backups out of the history.
stop_if_shrunken() {
  local largest_size largest_name
  read -r largest_size largest_name < <(find "$backup_dir" -maxdepth 1 -type f \
    -name 'gateKeeper-????-??-??.archive.gz' -printf '%s %f\n' | sort -rn | head -n 1)
  if (($(stat -c %s "$backup_dir/$name") * 2 < largest_size)); then
    fail "the backup of today is less than half the size of $largest_name, no old backup is deleted, check the data"
  fi
}

install -d -m 700 "$backup_dir" || fail "cannot create $backup_dir"
exec 9> "$backup_dir/.lock" || fail "cannot write to $backup_dir"
flock --nonblock 9 || fail "another run is still active"

today=$(TZ=Europe/Berlin date +%F)
name=gateKeeper-$today.archive.gz
trap 'fail "the run was aborted"' HUP INT TERM

# The job also runs after every boot, which must not replace the good backup of the night.
if [[ -f $backup_dir/$name ]] && is_valid_archive "$backup_dir/$name"; then
  exit_code=2
  stop_if_shrunken
  delete_old_backups || fail "old backups could not be deleted"
  report "result=skipped stored=no reason=\"the backup of today already exists\" file=$name"
  exit 0
fi

trap 'trap "" HUP INT TERM; clean_up' EXIT
# Left over when the last run was killed or the power failed.
clean_up

timeout --kill-after=30s "${MONGODB_BACKUP_TIMEOUT:-30m}" \
  docker compose -f docker-compose.backup.yml run --rm -T --name "$container" mongodb-backup \
  < /dev/null > "$partial" 9>&-
status=$?
case $status in
  0) ;;
  64) fail "a backup secret is unreadable, empty or has other characters than letters and digits, see the line above" ;;
  124 | 137) fail "the dump did not finish in time or was killed" ;;
  *) fail "the container did not start or mongodump failed with exit code $status, see the lines above" ;;
esac

is_valid_archive "$partial" || fail "the dump is not a complete archive of the gateKeeper database"

{ sync "$partial" && mv -fT "$partial" "$backup_dir/$name"; } || fail "cannot write $name to the disk"
stored=yes
exit_code=2
sync "$backup_dir" || fail "cannot write $backup_dir to the disk"

stop_if_shrunken
delete_old_backups || fail "old backups could not be deleted"
report "result=success stored=yes file=$name bytes=$(stat -c %s "$backup_dir/$name")"
exit 0
