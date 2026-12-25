"""Tests for the MongoDB backup scripts. They need bash and Python only: docker, the MongoDB programs and the clock
are stubs in a temporary folder.

Run with: python3 -m unittest discover -s mongodb-backup/tests
"""

import gzip
import json
import os
import re
import shutil
import signal
import stat
import subprocess
import tempfile
import threading
import time
import unittest
from datetime import date, datetime, timedelta, timezone
from http.server import BaseHTTPRequestHandler, HTTPServer
from pathlib import Path

SCRIPTS = Path(__file__).resolve().parents[1]
COMPOSE_FILE = SCRIPTS.parent / "docker-compose.backup.yml"
PASSWORD = "Secret4711pass"
USER = "backupuser"

STUBS = {
    # Runs the container script on the host, or fails the way Docker does.
    "docker": r"""#!/bin/bash
echo "$*" >> "$STUB_LOG/docker"
[[ $1 == rm ]] && exit 0
case $DOCKER_MODE in
  cannot-start) echo "Error response from daemon: no such image" >&2; exit 125 ;;
  hang) echo partial; exec sleep 60 ;;
  slow) sleep 1 ;;
  truncate) bash mongodb-backup/container/dump.sh | head -c 60; exit 0 ;;
esac
exec bash mongodb-backup/container/dump.sh
""",
    "mongodump": r"""#!/usr/bin/env python3
import os, struct, sys
log = os.environ["STUB_LOG"]
config = next(a for a in sys.argv if a.startswith("--config=")).split("=", 1)[1]
uri = open(config).read()
open(log + "/args", "a").write(" ".join(sys.argv) + "\n")
open(log + "/environment", "a").write(repr(dict(os.environ)))
open(log + "/config", "w").write(uri)
mode = os.environ.get("MONGODUMP_MODE", "ok")
out = sys.stdout.buffer
def text(name, value):
    return b"\x02" + name + b"\0" + struct.pack("<i", len(value) + 1) + value + b"\0"
def document(body):
    return struct.pack("<i", len(body) + 5) + body + b"\0"
magic = struct.pack("<I", 0x8199E26D)
header = document(text(b"version", b"0.1"))
collection = document(text(b"db", b"gateKeeper") + text(b"collection", b"players"))
if mode == "fail":
    out.write(magic + header)
    print("Failed: can't connect with " + uri, file=sys.stderr)
    print("password was " + os.environ["TEST_PASSWORD"], file=sys.stderr)
    sys.exit(1)
if mode == "empty":
    out.write(magic + header + b"\xff" * 4)
elif mode == "garbage":
    out.write(b"some text about gateKeeper")
else:
    out.write(magic + header + collection + b"\xff" * 4 + os.urandom(200) + b"\xff" * 4)
print("writing gateKeeper.players to archive on stdout", file=sys.stderr)
""",
    "mongod": '#!/bin/bash\nexit "${MONGOD_EXIT:-0}"\n',
    "mongorestore": """#!/bin/bash
printf '%s\\n' "$@" > "$STUB_LOG/mongorestore"
cat > "$STUB_LOG/restored"
exit "${MONGORESTORE_EXIT:-0}"
""",
    "mongosh": """#!/bin/bash
printf '%s\\n' "$@" > "$STUB_LOG/mongosh"
exit "${MONGOSH_EXIT:-0}"
""",
    # Stands in for Grafana Cloud. Keeps its arguments, the file with the secret and the request.
    "curl": r"""#!/bin/bash
printf '%s\n' "$@" > "$STUB_LOG/curl"
env > "$STUB_LOG/curl-environment"
while (($# > 0)); do [[ $1 == --config ]] && cat "$2" > "$STUB_LOG/curl-config"; shift; done
cat > "$STUB_LOG/curl-request"
[[ ${GRAFANA_MODE:-} == hang ]] && exec sleep 60
printf '%s' "${GRAFANA_STATUS:-200}"
exit "${GRAFANA_EXIT:-0}"
""",
    # Only "now" is faked; date arithmetic still goes to the real command.
    "date": r"""#!/bin/bash
for argument in "$@"; do
  [[ $argument == -d ]] && exec /usr/bin/date "$@"
done
exec /usr/bin/date -d "@$FAKE_NOW" "$@"
""",
}


class ScriptTest(unittest.TestCase):
    def setUp(self):
        self.repo = Path(tempfile.mkdtemp(prefix="gatekeeper backup "))
        self.addCleanup(shutil.rmtree, self.repo)
        shutil.copytree(SCRIPTS, self.repo / "mongodb-backup", ignore=shutil.ignore_patterns("tests"))
        for folder in ("bin", "log", "secrets", "backups"):
            (self.repo / folder).mkdir()
        for name, content in STUBS.items():
            stub = self.repo / "bin" / name
            stub.write_text(content)
            stub.chmod(0o755)
        self.secret("mongoDbConnectionString", "cluster.example.invalid/?retryWrites=true&w=majority\r\n")
        self.secret("mongoDbBackupUser", USER + "\n")
        self.secret("mongoDbBackupPassword", PASSWORD + "\n")
        self.keycloak_dump = self.repo / "backups" / "keycloak_dump_utf8.sql"
        self.keycloak_dump.write_text("keycloak")
        self.backups = self.repo / "backups" / "mongodb"
        self.environment = {
            "PATH": f"{self.repo}/bin:/usr/local/bin:/usr/bin:/bin",
            "LANG": "C.UTF-8",
            "STUB_LOG": str(self.repo / "log"),
            "SECRETS_DIR": str(self.repo / "secrets"),
            "TEST_PASSWORD": PASSWORD,
        }

    def tearDown(self):
        self.assertEqual("keycloak", self.keycloak_dump.read_text())

    def secret(self, name, value):
        (self.repo / "secrets" / name).write_text(value, encoding="utf-8")

    def log(self, name):
        path = self.repo / "log" / name
        return path.read_text() if path.exists() else ""

    def start(self, script, **environment):
        return subprocess.Popen(
            ["bash", f"mongodb-backup/{script}"], cwd=self.repo, env=self.environment | environment,
            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)

    def run_script(self, script, **environment):
        process = self.start(script, **environment)
        self.output, _ = process.communicate(timeout=60)
        return process.returncode

    def backup(self, day="2026-12-23", at="02:30", **environment):
        """Runs the job at the given UTC time; 02:30 UTC is 03:30 in Berlin in winter."""
        now = datetime.fromisoformat(f"{day}T{at}").replace(tzinfo=timezone.utc)
        return self.run_script("backup.sh", FAKE_NOW=str(int(now.timestamp())), **environment)

    def existing(self, *days):
        self.backups.mkdir(exist_ok=True)
        for day in days:
            (self.backups / f"gateKeeper-{day}.archive.gz").write_text("old")

    def assert_result(self, result, stored, detail=""):
        """The run must end with exactly one result line, which the log monitoring looks for."""
        lines = [line for line in self.output.splitlines() if "result=" in line]
        self.assertEqual(1, len(lines), self.output)
        self.assertEqual(lines[0], self.output.splitlines()[-1])
        self.assertTrue(lines[0].startswith(f"mongodb-backup result={result} stored={stored} "), lines[0])
        self.assertIn(detail, lines[0])

    def days(self):
        return [path.name[11:21] for path in sorted(self.backups.glob("gateKeeper-*"))]


class DumpTests(ScriptTest):
    def test_stores_one_private_compressed_archive(self):
        self.assertEqual(0, self.backup(), self.output)
        self.assert_result("success", "yes", "file=gateKeeper-2026-12-23.archive.gz bytes=")
        file = self.backups / "gateKeeper-2026-12-23.archive.gz"
        self.assertIn(b"gateKeeper", gzip.decompress(file.read_bytes()))
        self.assertEqual(0o600, stat.S_IMODE(file.stat().st_mode))
        self.assertEqual(0o700, stat.S_IMODE(self.backups.stat().st_mode))
        self.assertEqual({".lock", file.name}, {path.name for path in self.backups.iterdir()})

    def test_connection_string_is_limited_to_the_database(self):
        self.backup()
        self.assertEqual(
            f'uri: "mongodb+srv://{USER}:{PASSWORD}@cluster.example.invalid/gateKeeper'
            '?retryWrites=true&w=majority"\n', self.log("config"))

    def test_connection_string_with_database_or_without_options(self):
        for value in ("cluster.example.invalid", "cluster.example.invalid/", "cluster.example.invalid/other"):
            self.secret("mongoDbConnectionString", value)
            shutil.rmtree(self.backups, ignore_errors=True)
            self.assertEqual(0, self.backup())
            self.assertTrue(self.log("config").endswith('@cluster.example.invalid/gateKeeper"\n'), self.log("config"))

    def test_credentials_are_not_in_arguments_environment_or_output(self):
        for day, mode in (("2026-12-22", "ok"), ("2026-12-23", "fail")):
            self.backup(day, MONGODUMP_MODE=mode)
            environment = self.log("environment").replace(f"'TEST_PASSWORD': '{PASSWORD}'", "")
            for value in (PASSWORD, USER):
                self.assertNotIn(value, self.output)
                self.assertNotIn(value, self.log("args"))
                self.assertNotIn(value, self.log("docker"))
                self.assertNotIn(value, environment)
        self.assertIn("password was ***", self.output)

    def test_unusable_secret_fails_with_its_name(self):
        for name in ("mongoDbBackupUser", "mongoDbBackupPassword"):
            for value in ("\n", "with space", "p@ss", "p%41ss", "pass/word", "p\u00e4ss", 'pa"ss'):
                self.secret(name, value)
                self.assertEqual(1, self.backup(), value)
                self.assert_result("failure", "no", "a backup secret is unreadable, empty or has other characters")
                self.assertIn(f"Secret {name} ", self.output)
                self.assertNotIn(value.strip() or "\0", self.output)
            (self.repo / "secrets" / name).unlink()
            self.assertEqual(1, self.backup())
            self.assertIn(f"Secret {name} cannot be read", self.output)
            self.secret(name, "Valid1")


class FailureTests(ScriptTest):
    OLD = ["2026-12-01", "2026-12-02", "2026-12-03", "2026-12-04", "2026-12-05"]

    def assert_failed_without_changes(self, reason, **environment):
        self.existing(*self.OLD)
        self.assertEqual(1, self.backup(**environment), self.output)
        self.assert_result("failure", "no", reason)
        self.assertEqual(self.OLD, self.days())
        self.assertFalse((self.backups / ".gateKeeper.partial").exists())

    def test_mongodump_fails_after_partial_output(self):
        self.assert_failed_without_changes("mongodump failed", MONGODUMP_MODE="fail")

    def test_container_cannot_start(self):
        self.assert_failed_without_changes("container did not start", DOCKER_MODE="cannot-start")

    def test_hanging_dump_is_stopped_and_its_container_removed(self):
        started = time.monotonic()
        self.assert_failed_without_changes("did not finish in time", DOCKER_MODE="hang", MONGODB_BACKUP_TIMEOUT="1s")
        self.assertLess(time.monotonic() - started, 20)
        self.assertEqual("rm --force --volumes thegatekeeper-mongodb-backup", self.log("docker").splitlines()[-1])

    def test_truncated_dump_with_exit_code_zero(self):
        self.assert_failed_without_changes("not a complete archive", DOCKER_MODE="truncate")

    def test_dump_without_collections(self):
        self.assert_failed_without_changes("not a complete archive", MONGODUMP_MODE="empty")

    def test_output_that_is_no_archive(self):
        self.assert_failed_without_changes("not a complete archive", MONGODUMP_MODE="garbage")

    def test_run_after_a_reboot_keeps_the_backup_of_the_day(self):
        self.assertEqual(0, self.backup())
        file = self.backups / "gateKeeper-2026-12-23.archive.gz"
        before = file.read_bytes()
        for mode in ("ok", "fail"):
            self.assertEqual(0, self.backup(at="20:00", MONGODUMP_MODE=mode))
            self.assert_result("skipped", "no", "already exists")
            self.assertEqual(before, file.read_bytes())
        self.assertEqual(1, self.log("docker").count(" run "))

    def test_damaged_backup_of_the_day_is_replaced(self):
        self.existing("2026-12-23")
        self.assertEqual(1, self.backup(MONGODUMP_MODE="fail"))
        self.assertEqual(0, self.backup())
        self.assert_result("success", "yes")
        self.assertEqual(0, self.backup())
        self.assert_result("skipped", "no")

    def test_run_after_a_reboot_makes_up_for_a_failed_night(self):
        self.assertEqual(1, self.backup(MONGODUMP_MODE="fail"))
        self.assertEqual(0, self.backup(at="20:00"))
        self.assertEqual(["2026-12-23"], self.days())

    def test_terminated_run_leaves_no_partial_file_or_container(self):
        self.existing(*self.OLD)
        process = self.start("backup.sh", FAKE_NOW="1798000000", DOCKER_MODE="hang", MONGODB_BACKUP_TIMEOUT="3s")
        while " run " not in self.log("docker"):
            time.sleep(0.05)
        process.send_signal(signal.SIGTERM)
        self.output, _ = process.communicate(timeout=30)
        self.assertEqual(1, process.returncode)
        self.assert_result("failure", "no", "aborted")
        self.assertEqual(self.OLD, self.days())
        self.assertFalse((self.backups / ".gateKeeper.partial").exists())
        self.assertTrue(self.log("docker").splitlines()[-1].startswith("rm --force"))

    def test_partial_file_of_a_killed_run_is_not_a_backup(self):
        self.existing()
        (self.backups / ".gateKeeper.partial").write_text("cut off")
        self.assertEqual(1, self.backup(DOCKER_MODE="cannot-start"))
        self.assertEqual([], self.days())
        self.assertFalse((self.backups / ".gateKeeper.partial").exists())

    def test_second_run_does_not_disturb_the_active_one(self):
        first = self.start("backup.sh", FAKE_NOW="1798000000", DOCKER_MODE="slow")
        while " run " not in self.log("docker"):
            time.sleep(0.05)
        calls = self.log("docker")
        self.assertEqual(1, self.backup())
        self.assert_result("failure", "no", "another run is still active")
        self.assertEqual(calls, self.log("docker"))
        first.communicate(timeout=30)
        self.assertEqual(0, first.returncode)
        self.assertEqual(1, len(self.days()))


class GrafanaTests(ScriptTest):
    AUTH = "MTIzNDU2NzpkdW1teStUb2tlbi8="

    def sent(self):
        """The severity and the text of the line in the request."""
        resource = json.loads(self.log("curl-request"))["resourceLogs"][0]
        self.assertEqual(
            {"service.name": "mongodb-backup", "deployment.environment.name": "Production"},
            {entry["key"]: entry["value"]["stringValue"] for entry in resource["resource"]["attributes"]})
        record = resource["scopeLogs"][0]["logRecords"][0]
        return record["severityNumber"], record["severityText"], record["body"]["stringValue"]

    def test_every_result_is_sent_as_it_is_in_the_log(self):
        self.secret("grafana_otlp_auth", self.AUTH + "\n")
        for result, stored, severity, environment in (
                ("failure", "no", (17, "Error"), {"MONGODUMP_MODE": "fail"}),
                ("success", "yes", (9, "Information"), {}),
                ("skipped", "no", (9, "Information"), {})):
            self.backup(**environment)
            self.assert_result(result, stored)
            self.assertEqual((*severity, self.output.splitlines()[-1]), self.sent())
        now = datetime(2026, 12, 23, 2, 30, tzinfo=timezone.utc)
        self.assertIn(f'"timeUnixNano":"{int(now.timestamp())}000000000"', self.log("curl-request"))
        self.assertEqual("https://otlp-gateway-prod-eu-west-4.grafana.net/otlp/v1/logs", self.log("curl").splitlines()[-1])

    def test_secret_is_read_however_it_was_copied_and_never_shown(self):
        for value in (self.AUTH, f"\ufeff{self.AUTH}\r\n", f"Basic {self.AUTH}\n",
                      f'OTEL_EXPORTER_OTLP_HEADERS="Authorization=Basic%20{self.AUTH}"\n'):
            self.secret("grafana_otlp_auth", value)
            self.backup(GRAFANA_STATUS="401")
            self.assertEqual(f'header = "Authorization: Basic {self.AUTH}"\n', self.log("curl-config"))
            for text in (self.output, self.log("curl"), self.log("curl-environment"), self.log("curl-request")):
                self.assertNotIn(self.AUTH, text)

    def test_secret_has_the_same_forms_as_in_the_backend(self):
        encoded = self.AUTH.replace("+", "%2B").replace("/", "%2F").replace("=", "%3D")
        for value in (f"\ufeff  basic {self.AUTH}\r\n", f"Basic {self.AUTH[:9]}\r\n{self.AUTH[9:]}\r\n", f'"Basic%20{encoded}"'):
            for encoding in ("utf-8", "utf-16"):
                (self.repo / "secrets" / "grafana_otlp_auth").write_bytes(value.encode(encoding))
                self.backup()
                self.assertEqual(f'header = "Authorization: Basic {self.AUTH}"\n', self.log("curl-config"), (value, encoding))

    def test_real_curl_tries_again_and_reports_the_last_status(self):
        self.secret("grafana_otlp_auth", self.AUTH)
        (self.repo / "bin" / "curl").unlink()
        answers = []
        received = []

        class GrafanaCloud(BaseHTTPRequestHandler):
            def do_POST(self):
                received.append((self.path, self.headers["Authorization"], self.rfile.read(int(self.headers["Content-Length"]))))
                body = b'{"message":"dummy answer 200"}'
                self.send_response(answers.pop(0))
                self.send_header("Content-Length", str(len(body)))
                self.end_headers()
                self.wfile.write(body)

            def log_message(self, *arguments):
                pass

        server = HTTPServer(("127.0.0.1", 0), GrafanaCloud)
        self.addCleanup(server.server_close)
        threading.Thread(target=server.serve_forever, daemon=True).start()
        self.addCleanup(server.shutdown)
        address = f"http://127.0.0.1:{server.server_port}/otlp"
        for statuses, problem in (([200], None), ([429, 503, 200], None), ([503, 503, 503], "status 503"), ([401], "status 401")):
            answers[:] = statuses
            received.clear()
            self.assertEqual(0, self.backup(GRAFANA_OTLP_ENDPOINT=address, no_proxy="*"))
            self.assertEqual(len(statuses), len(received), self.output)
            self.assertEqual({("/otlp/v1/logs", f"Basic {self.AUTH}")}, {request[:2] for request in received})
            self.assertEqual(1, len({request[2] for request in received}))
            if problem:
                self.assertTrue(self.output.splitlines()[-1].endswith("did not reach Grafana Cloud: " + problem), self.output)
            else:
                self.assertIn("result=", self.output.splitlines()[-1])
            self.assertNotIn("dummy answer", self.output)

    def test_without_secret_nothing_is_sent(self):
        for value in (None, "", "\r\n", "Basic \n"):
            if value is not None:
                self.secret("grafana_otlp_auth", value)
            self.backup()
            self.assertEqual("", self.log("curl"))
            self.assertIn("result=", self.output.splitlines()[-1])

    def test_failed_sending_changes_nothing_about_the_backup(self):
        self.secret("grafana_otlp_auth", self.AUTH)
        for day, reason, environment in (
                ("2026-12-20", "status 401", {"GRAFANA_STATUS": "401"}),
                ("2026-12-21", "curl failed with exit code 6", {"GRAFANA_STATUS": "000", "GRAFANA_EXIT": "6"}),
                ("2026-12-22", None, {"GRAFANA_MODE": "hang", "GRAFANA_TIMEOUT": "1s"})):
            self.assertEqual(0, self.backup(day, **environment), self.output)
            self.assertIn("result=success stored=yes", self.output)
            self.assertEqual(day, self.days()[-1])
            if reason:
                self.assertTrue(self.output.splitlines()[-1].endswith("did not reach Grafana Cloud: " + reason), self.output)
        self.assertEqual(1, self.backup("2026-12-23", MONGODUMP_MODE="fail", GRAFANA_STATUS="500"))

    def test_broken_secret_is_not_shown(self):
        self.secret("grafana_otlp_auth", 'dummy"broken\n')
        self.assertEqual(0, self.backup())
        self.assertIn("grafana_otlp_auth is broken", self.output)
        self.assertNotIn('dummy"broken', self.output)
        self.assertEqual("", self.log("curl"))

    def test_address_can_be_changed_for_backend_and_backup_together(self):
        self.secret("grafana_otlp_auth", self.AUTH)
        for value, address in (("https://other.invalid/otlp/", "https://other.invalid/otlp/v1/logs"),
                               ("https://other.invalid/otlp/v1/logs", "https://other.invalid/otlp/v1/logs"),
                               ('"https://other.invalid/otlp"\r', "https://other.invalid/otlp/v1/logs"),
                               ("'https://other.invalid/otlp' # EU  ", "https://other.invalid/otlp/v1/logs"),
                               ("http://other.invalid/otlp", "")):
            (self.repo / "log" / "curl").unlink(missing_ok=True)
            (self.repo / ".env").write_text(f"KEYCLOAK_VERSION=26.0.0\nGRAFANA_OTLP_ENDPOINT={value}\n")
            self.backup()
            self.assertEqual(address, (self.log("curl").splitlines() or [""])[-1])


class RetentionTests(ScriptTest):
    def test_keeps_three_nights_and_three_sundays(self):
        first = date(2026, 11, 20)
        self.existing(*[str(first + timedelta(days=n)) for n in range(33)])
        self.assertEqual(0, self.backup("2026-12-23"))
        self.assertEqual(
            ["2026-12-06", "2026-12-13", "2026-12-20", "2026-12-21", "2026-12-22", "2026-12-23"], self.days())

    def test_sunday_among_the_last_three_nights_counts_for_both(self):
        first = date(2026, 11, 20)
        self.existing(*[str(first + timedelta(days=n)) for n in range(31)])
        self.assertEqual(0, self.backup("2026-12-21"))
        self.assertEqual(["2026-12-06", "2026-12-13", "2026-12-19", "2026-12-20", "2026-12-21"], self.days())

    def test_missing_nights_do_not_shrink_the_history(self):
        self.existing("2026-08-02", "2026-08-09", "2026-08-12", "2026-08-16", "2026-08-18", "2026-08-19")
        self.assertEqual(0, self.backup("2026-12-23"))
        self.assertEqual(["2026-08-02", "2026-08-09", "2026-08-16", "2026-08-18", "2026-08-19", "2026-12-23"],
                         self.days())

    def test_night_by_night_never_more_than_six_and_two_to_three_weeks_back(self):
        start = date(2026, 10, 1)
        for n in range(40):
            day = start + timedelta(days=n)
            self.assertEqual(0, self.backup(str(day)))
            kept = [date.fromisoformat(value) for value in self.days()]
            self.assertLessEqual(len(kept), 6)
            self.assertEqual(day, kept[-1])
            if n >= 21:
                self.assertTrue(14 <= (day - kept[0]).days <= 20, (day, kept))

    def test_other_files_are_never_touched(self):
        self.existing("2026-12-01", "2026-12-02", "2026-12-03", "2026-12-04", "2099-01-01", "2026-02-31")
        others = ["notes.txt", "gateKeeper-2026-12-01.archive.gz.copy", "my gateKeeper-2026-12-01.archive.gz"]
        for name in others:
            (self.backups / name).write_text("mine")
        self.assertEqual(0, self.backup("2026-12-23"))
        for name in others:
            self.assertTrue((self.backups / name).exists(), name)
        self.assertTrue((self.backups / "gateKeeper-2099-01-01.archive.gz").exists())
        self.assertFalse((self.backups / "gateKeeper-2026-12-01.archive.gz").exists())

    def test_date_is_the_one_in_berlin(self):
        self.assertEqual(0, self.backup("2026-07-04", at="22:30"))
        self.assertEqual(0, self.backup("2026-12-04", at="22:30"))
        self.assertEqual(["2026-07-05", "2026-12-04"], self.days())

    def test_failed_deletion_is_reported(self):
        self.existing("2026-12-01", "2026-12-02", "2026-12-03", "2026-12-04")
        old = self.days()
        remove = self.repo / "bin" / "rm"
        remove.write_text('#!/bin/bash\n[[ $* == *archive.gz ]] && exit 1\nexec /usr/bin/rm "$@"\n')
        remove.chmod(0o755)
        self.assertEqual(2, self.backup())
        self.assert_result("failure", "yes", "old backups could not be deleted")
        self.assertEqual(old + ["2026-12-23"], self.days())

        self.assertEqual(2, self.backup())
        self.assert_result("failure", "no", "old backups could not be deleted")

        remove.unlink()
        self.assertEqual(0, self.backup())
        self.assert_result("skipped", "no")
        self.assertEqual(["2026-12-03", "2026-12-04", "2026-12-23"], self.days())

    def test_files_dated_in_the_future_do_not_count(self):
        self.existing("2026-12-20", "2026-12-21", "2026-12-22", "2027-01-03", "2027-01-10", "2027-01-17")
        self.assertEqual(0, self.backup("2026-12-23"))
        self.assertEqual(["2026-12-20", "2026-12-21", "2026-12-22", "2026-12-23",
                          "2027-01-03", "2027-01-10", "2027-01-17"], self.days())
        self.assertIn("ignored file=gateKeeper-2027-01-03.archive.gz", self.output)

    def test_shrunken_backup_is_stored_but_deletes_nothing(self):
        self.existing("2026-12-01", "2026-12-02", "2026-12-03", "2026-12-04")
        large = self.backups / "gateKeeper-2026-12-02.archive.gz"
        large.write_bytes(b"x" * 5000)
        reason = "less than half the size of gateKeeper-2026-12-02.archive.gz"
        self.assertEqual(2, self.backup("2026-12-22"))
        self.assert_result("failure", "yes", reason)
        self.assertEqual(2, self.backup("2026-12-22"))
        self.assert_result("failure", "no", reason)
        self.assertEqual(2, self.backup("2026-12-23"))
        self.assertEqual(6, len(self.days()))

        large.unlink()
        self.assertEqual(0, self.backup("2026-12-23"))
        self.assertEqual(["2026-12-04", "2026-12-22", "2026-12-23"], self.days())

    def test_half_the_size_is_not_shrunken(self):
        self.assertEqual(0, self.backup("2026-12-22"))
        file = self.backups / "gateKeeper-2026-12-22.archive.gz"
        large = self.backups / "gateKeeper-2026-12-21.archive.gz"
        large.write_bytes(b"x" * (file.stat().st_size * 2))
        self.assertEqual(0, self.backup("2026-12-22"))
        large.write_bytes(b"x" * (file.stat().st_size * 2 + 1))
        self.assertEqual(2, self.backup("2026-12-22"))


class RestoreTests(ScriptTest):
    def restore(self, **environment):
        self.backups.mkdir(exist_ok=True)
        for day in ("2026-12-22", "2026-12-23"):
            (self.backups / f"gateKeeper-{day}.archive.gz").write_bytes(gzip.compress(day.encode()))
        return self.run_script("container/restore-test.sh", BACKUPS_DIR=str(self.backups), **environment)

    def test_newest_backup_goes_to_the_test_database_only(self):
        self.assertEqual(0, self.restore(), self.output)
        self.assertEqual("2026-12-23", self.log("restored"))
        self.assertEqual(
            ["--host=127.0.0.1", "--archive", "--stopOnError", "--nsInclude=gateKeeper.*", "--nsFrom=gateKeeper.*",
             "--nsTo=gateKeeper_restore_test.*"], self.log("mongorestore").splitlines())
        self.assertIn("gateKeeper_restore_test", self.log("mongosh").splitlines())
        self.assertIn("Restore test passed", self.output)

    def test_any_error_fails_the_restore_test(self):
        for program in ("MONGOD", "MONGORESTORE", "MONGOSH"):
            self.assertNotEqual(0, self.restore(**{f"{program}_EXIT": "1"}), program)
            self.assertNotIn("passed", self.output)

    def test_restore_container_has_no_network_and_no_secrets(self):
        services = COMPOSE_FILE.read_text().split("\nsecrets:\n")[0]
        service = re.search(r"^  mongodb-restore-test:\n((?:    .*\n|\n)+)", services + "\n", re.M).group(1)
        self.assertRegex(service, r"(?m)^    network_mode: none$")
        self.assertNotRegex(service, r"(?m)^    (secrets|networks|environment|env_file):")
        self.assertIn("- ./backups/mongodb:/backups:ro\n", service)


if __name__ == "__main__":
    unittest.main()
