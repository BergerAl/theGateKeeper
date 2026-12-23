"""Tests for the MongoDB backup scripts. They need bash and Python only: docker, mongodump, systemctl and the clock
are stubs in a temporary folder, and the webhook is a server on localhost.

Run with: python3 -m unittest discover -s mongodb-backup/tests
"""

import gzip
import json
import os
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
PASSWORD = "p@ss:w/rd%$ü'\"x"
ENCODED_PASSWORD = "p%40ss%3Aw%2Frd%25%24%C3%BC%27%22x"
USER = "backup-user"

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
    # Only "now" is faked; date arithmetic still goes to the real command.
    "date": r"""#!/bin/bash
for argument in "$@"; do
  [[ $argument == -d ]] && exec /usr/bin/date "$@"
done
exec /usr/bin/date -d "@$FAKE_NOW" "$@"
""",
    "systemctl": r"""#!/bin/bash
case $* in
  *Result*) echo "$UNIT_RESULT" ;;
  *ExecMainStatus*) echo "$UNIT_STATUS" ;;
esac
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
            "no_proxy": "*",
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

    def days(self):
        return [path.name[11:21] for path in sorted(self.backups.glob("gateKeeper-*"))]


class DumpTests(ScriptTest):
    def test_stores_one_private_compressed_archive(self):
        self.assertEqual(0, self.backup(), self.output)
        file = self.backups / "gateKeeper-2026-12-23.archive.gz"
        self.assertIn(b"gateKeeper", gzip.decompress(file.read_bytes()))
        self.assertEqual(0o600, stat.S_IMODE(file.stat().st_mode))
        self.assertEqual(0o700, stat.S_IMODE(self.backups.stat().st_mode))
        self.assertEqual({".lock", file.name}, {path.name for path in self.backups.iterdir()})

    def test_connection_string_is_encoded_and_limited_to_the_database(self):
        self.backup()
        self.assertEqual(
            f'uri: "mongodb+srv://{USER}:{ENCODED_PASSWORD}@cluster.example.invalid/gateKeeper'
            '?retryWrites=true&w=majority"\n', self.log("config"))

    def test_connection_string_with_database_or_without_options(self):
        for value in ("cluster.example.invalid", "cluster.example.invalid/", "cluster.example.invalid/other"):
            self.secret("mongoDbConnectionString", value)
            self.assertEqual(0, self.backup())
            self.assertTrue(self.log("config").endswith('@cluster.example.invalid/gateKeeper"\n'), self.log("config"))

    def test_credentials_are_not_in_arguments_environment_or_output(self):
        for mode in ("ok", "fail"):
            self.backup(MONGODUMP_MODE=mode)
            environment = self.log("environment").replace(repr(PASSWORD), "")
            for value in (PASSWORD, ENCODED_PASSWORD, USER):
                self.assertNotIn(value, self.output)
                self.assertNotIn(value, self.log("args"))
                self.assertNotIn(value, self.log("docker"))
                self.assertNotIn(value, environment)
        self.assertIn("password was ***", self.output)

    def test_missing_or_empty_secret_fails(self):
        self.secret("mongoDbBackupPassword", "\n")
        self.assertEqual(10, self.backup())
        self.assertIn("Secret mongoDbBackupPassword is empty", self.output)
        (self.repo / "secrets" / "mongoDbBackupPassword").unlink()
        self.assertEqual(10, self.backup())
        self.assertIn("Secret mongoDbBackupPassword cannot be read", self.output)


class FailureTests(ScriptTest):
    OLD = ["2026-12-01", "2026-12-02", "2026-12-03", "2026-12-04", "2026-12-05"]

    def assert_failed_without_changes(self, exit_code, **environment):
        self.existing(*self.OLD)
        self.assertEqual(exit_code, self.backup(**environment), self.output)
        self.assertEqual(self.OLD, self.days())
        self.assertFalse((self.backups / ".gateKeeper.partial").exists())

    def test_mongodump_fails_after_partial_output(self):
        self.assert_failed_without_changes(10, MONGODUMP_MODE="fail")

    def test_container_cannot_start(self):
        self.assert_failed_without_changes(10, DOCKER_MODE="cannot-start")

    def test_hanging_dump_is_stopped_and_its_container_removed(self):
        started = time.monotonic()
        self.assert_failed_without_changes(11, DOCKER_MODE="hang", MONGODB_BACKUP_TIMEOUT="1s")
        self.assertLess(time.monotonic() - started, 20)
        self.assertEqual("rm --force thegatekeeper-mongodb-backup", self.log("docker").splitlines()[-1])

    def test_truncated_dump_with_exit_code_zero(self):
        self.assert_failed_without_changes(12, DOCKER_MODE="truncate")

    def test_dump_without_collections(self):
        self.assert_failed_without_changes(12, MONGODUMP_MODE="empty")

    def test_output_that_is_no_archive(self):
        self.assert_failed_without_changes(12, MONGODUMP_MODE="garbage")

    def test_failed_second_run_keeps_the_backup_of_the_same_day(self):
        self.assertEqual(0, self.backup())
        before = (self.backups / "gateKeeper-2026-12-23.archive.gz").read_bytes()
        self.assertEqual(10, self.backup(MONGODUMP_MODE="fail"))
        self.assertEqual(before, (self.backups / "gateKeeper-2026-12-23.archive.gz").read_bytes())

    def test_terminated_run_leaves_no_partial_file_or_container(self):
        self.existing(*self.OLD)
        process = self.start("backup.sh", FAKE_NOW="1798000000", DOCKER_MODE="hang", MONGODB_BACKUP_TIMEOUT="3s")
        while " run " not in self.log("docker"):
            time.sleep(0.05)
        process.send_signal(signal.SIGTERM)
        process.communicate(timeout=30)
        self.assertEqual(143, process.returncode)
        self.assertEqual(self.OLD, self.days())
        self.assertFalse((self.backups / ".gateKeeper.partial").exists())
        self.assertTrue(self.log("docker").splitlines()[-1].startswith("rm --force"))

    def test_partial_file_of_a_killed_run_is_not_a_backup(self):
        self.existing()
        (self.backups / ".gateKeeper.partial").write_text("cut off")
        self.assertEqual(10, self.backup(DOCKER_MODE="cannot-start"))
        self.assertEqual([], self.days())
        self.assertFalse((self.backups / ".gateKeeper.partial").exists())

    def test_second_run_waits_for_the_first(self):
        first = self.start("backup.sh", FAKE_NOW="1798000000", DOCKER_MODE="slow")
        while " run " not in self.log("docker"):
            time.sleep(0.05)
        second = self.start("backup.sh", FAKE_NOW="1798000000")
        time.sleep(0.4)
        self.assertEqual(1, self.log("docker").count(" run "))
        self.assertIsNone(second.poll())
        first.communicate(timeout=30)
        second.communicate(timeout=30)
        self.assertEqual((0, 0), (first.returncode, second.returncode))
        self.assertEqual(1, len(self.days()))

    def test_run_gives_up_when_another_one_never_ends(self):
        first = self.start("backup.sh", FAKE_NOW="1798000000", DOCKER_MODE="slow")
        while " run " not in self.log("docker"):
            time.sleep(0.05)
        self.assertEqual(15, self.backup(MONGODB_BACKUP_LOCK_WAIT="0.1"))
        first.communicate(timeout=30)
        self.assertEqual(0, first.returncode)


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
        remove = self.repo / "bin" / "rm"
        remove.write_text('#!/bin/bash\n[[ $* == *archive.gz ]] && exit 1\nexec /usr/bin/rm "$@"\n')
        remove.chmod(0o755)
        self.assertEqual(14, self.backup())
        self.assertIn("2026-12-23", self.days())


class Webhook(BaseHTTPRequestHandler):
    def do_POST(self):
        self.server.requests.append((self.path, json.loads(self.rfile.read(int(self.headers["Content-Length"])))))
        self.send_response(self.server.responses.pop(0) if self.server.responses else 204)
        self.end_headers()

    def log_message(self, *arguments):
        pass


class NotificationTests(ScriptTest):
    def setUp(self):
        super().setUp()
        self.server = HTTPServer(("127.0.0.1", 0), Webhook)
        self.server.requests, self.server.responses = [], []
        threading.Thread(target=self.server.serve_forever, daemon=True).start()
        self.addCleanup(self.server.server_close)
        self.addCleanup(self.server.shutdown)
        self.secret("discordWebhook", f"http://127.0.0.1:{self.server.server_port}/api/webhooks/1/token\n")

    def notify(self, result="exit-code", status="10", **environment):
        return self.run_script("notify-failure.sh", FAKE_NOW="1798000000", UNIT_RESULT=result, UNIT_STATUS=status,
                               NOTIFY_RETRY_DELAY="0", **environment)

    def test_message_names_the_reason(self):
        reasons = {
            ("exit-code", "10"): "container did not start or mongodump failed",
            ("exit-code", "11"): "did not finish in time",
            ("exit-code", "12"): "incomplete or empty",
            ("exit-code", "13"): "could not be written",
            ("exit-code", "14"): "The new backup was stored",
            ("exit-code", "15"): "another run",
            ("timeout", "15"): "did not finish in time",
            ("signal", "9"): "aborted",
            ("exit-code", "127"): "could not start",
        }
        for (result, status), reason in reasons.items():
            self.assertEqual(0, self.notify(result, status))
            path, body = self.server.requests[-1]
            self.assertEqual("/api/webhooks/1/token", path)
            self.assertEqual("The Gate Keeper", body["username"])
            self.assertIn(reason, body["content"])
            self.assertIn("2026-12-23", body["content"])
        self.assertEqual(len(reasons), len(self.server.requests))

    def test_empty_webhook_sends_nothing(self):
        self.secret("discordWebhook", "\n")
        self.assertEqual(0, self.notify())
        self.assertIn("No Discord webhook is set", self.output)
        self.assertEqual([], self.server.requests)

    def test_retries_until_delivered(self):
        self.server.responses = [500, 429]
        self.assertEqual(0, self.notify())
        self.assertEqual(3, len(self.server.requests))

    def test_unreachable_webhook_fails_without_leaking_it(self):
        self.secret("discordWebhook", "http://127.0.0.1:1/api/webhooks/1/token")
        self.assertEqual(1, self.notify(NOTIFY_ATTEMPTS="2"))
        self.assertIn("could not be delivered", self.output)
        self.assertNotIn("token", self.output)

    def test_rejected_message_is_not_repeated(self):
        self.server.responses = [404]
        self.assertEqual(1, self.notify())
        self.assertEqual(1, len(self.server.requests))
        self.assertNotIn("token", self.output)


if __name__ == "__main__":
    unittest.main()
