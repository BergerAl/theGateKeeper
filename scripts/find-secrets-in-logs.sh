#!/bin/bash
# Searches one day of container logs for the values in ./secrets and never prints a value. See README "Logs".
#   sudo scripts/find-secrets-in-logs.sh        the last 24 hours of every container
#   sudo scripts/find-secrets-in-logs.sh 2h     another period, as in "docker compose logs --since"
#   ... | sudo scripts/find-secrets-in-logs.sh -    any other log from standard input
# Exit codes: 0 = no secret found, 1 = found, 2 = the search is incomplete.
set -uo pipefail
export LC_ALL=C

cd "$(dirname "${BASH_SOURCE[0]}")/.." || exit 2
since=${1:-24h}
secrets_dir=${SECRETS_DIR:-secrets}

shopt -s nullglob
files=()
for file in "$secrets_dir"/*; do
  [[ -f $file ]] && files+=("$file")
done
if ((${#files[@]} == 0)); then
  echo "No secret files in $secrets_dir" >&2
  exit 2
fi
for file in "${files[@]}"; do
  if [[ ! -r $file ]]; then
    echo "$file cannot be read, run the script with sudo" >&2
    exit 2
  fi
done

read_logs() {
  if [[ $since == - ]]; then
    cat
  else
    docker compose logs --no-color --timestamps --since "$since"
  fi
}

# awk reads the values from the files itself, so that they are in no argument, variable or temporary file.
# shellcheck disable=SC2016
read_logs | awk '
  function add(value, name, kind) {
    if (value == "" || (name, value) in known) return
    known[name, value] = 1
    values[++count] = value
    names[count] = name
    kinds[count] = kind == "secret" && length(value) < 8 ? "short" : kind
  }

  # True when the value stands on its own and is not part of a longer word.
  function has_word(line, value,    start, at, before, after) {
    start = 1
    while ((at = index(substr(line, start), value)) > 0) {
      at += start - 1
      before = at == 1 ? "" : substr(line, at - 1, 1)
      after = substr(line, at + length(value), 1)
      if (before !~ /[A-Za-z0-9_]/ && after !~ /[A-Za-z0-9_]/) return 1
      start = at + 1
    }
    return 0
  }

  BEGIN {
    for (i = 1; i < ARGC; i++) {
      file = ARGV[i]
      name = file
      sub(/.*\//, "", name)
      # Names and public values: they can be in a log for another reason.
      kind = name ~ /^(mongoDbUser|mongoDbBackupUser|keycloak_admin|vapid_public_key|vapid_subject)$/ ? "known" : "secret"
      empty = 1
      while ((status = (getline line < file)) > 0) {
        gsub(/^[ \t\r]+|[ \t\r]+$/, "", line)
        if (line == "") continue
        empty = 0
        add(line, name, kind)
        # Parts that are secret on their own: the token of the webhook, the host without the options.
        part = line
        if (name == "discordWebhook") { sub(/[?#].*/, "", part); sub(/\/+$/, "", part); sub(/.*\//, "", part); add(part, name, kind) }
        if (name == "mongoDbConnectionString") { sub(/[\/?].*/, "", part); add(part, name, kind) }
      }
      if (status < 0) { print name " cannot be read"; failed = 1 }
      else if (empty) print name ": empty, not searched"
      close(file)
      ARGV[i] = ""
    }
  }

  {
    # Docker puts "<container> | <time> " in front. Only this part of a line is ever printed.
    place = "line " NR
    if (match($0, /^[A-Za-z0-9_.-]+ +\| [0-9]+-[0-9]+-[0-9]+T[0-9:.]+Z /)) {
      split(substr($0, 1, RLENGTH), prefix, / +(\| )?/)
      place = prefix[1] " at " prefix[2]
      lines_of[prefix[1]]++
      if (!(prefix[1] in oldest) || prefix[2] < oldest[prefix[1]]) oldest[prefix[1]] = prefix[2]
    }
    delete counted
    for (i = 1; i <= count; i++) {
      hit = names[i] SUBSEP kinds[i]
      if (hit in counted) continue
      if (kinds[i] == "secret" ? index($0, values[i]) : has_word($0, values[i])) {
        counted[hit] = 1
        if (!(hit in hits)) first[hit] = place
        hits[hit]++
      }
    }
  }

  END {
    if (failed) exit 2
    if (NR == 0) { print "The log is empty, nothing was searched"; exit 2 }
    for (container in oldest) print container ": " lines_of[container] " lines since " oldest[container]
    print NR " lines searched"
    for (hit in hits) {
      split(hit, part_of, SUBSEP)
      text = part_of[1] " in " hits[hit] " lines, first: " first[hit]
      if (part_of[2] == "known") print "Note: " text " (a name or public value, not a secret)"
      else {
        found = 1
        print "FOUND " text (part_of[2] == "short" ? " (a short value, may be a coincidence)" : "")
      }
    }
    if (found) exit 1
    print "No secrets found"
  }
' "${files[@]}"
status=("${PIPESTATUS[@]}")
if ((status[0] != 0 && status[1] != 1)); then
  echo "The logs could not be read completely" >&2
  exit 2
fi
exit "${status[1]}"
