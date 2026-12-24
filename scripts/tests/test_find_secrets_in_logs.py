"""Runs find-secrets-in-logs.sh with dummy secrets and a fake docker command."""

import os
import pathlib
import subprocess
import tempfile
import unittest

SCRIPT = pathlib.Path(__file__).resolve().parents[1] / "find-secrets-in-logs.sh"
SECRETS = {
    "api_key": "RGAPI-dummy-key",
    "mongoDbConnectionString": "cluster0.dummy.example.net/?retryWrites=true\n",
    "mongoDbUser": "gatekeeper",
    "mongoDbPassword": "dummy.*Pass[w0rd\\\r\n",
    "discordWebhook": "https://discord.invalid/api/webhooks/12/dummyToken",
    "keycloak_admin": "admin",
    "keycloak_admin_password": "abc12",
    "vapid_private_key": "",
    "vapid_subject": "  \n",
}
PREFIX = "the-gate-keeper-1  | 2026-12-24T10:00:0{}.5Z "


class FindSecretsInLogs(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = pathlib.Path(folder.name)
        self.secrets = self.root / "secrets"
        self.secrets.mkdir()
        for name, value in SECRETS.items():
            (self.secrets / name).write_bytes(value.encode())

    def run_script(self, *lines, args=(), docker_exit=0):
        (self.root / "log").write_text("".join(line + "\n" for line in lines))
        docker = self.root / "docker"
        docker.write_text(f'#!/bin/sh\necho "$@" > "{self.root}/args"\ncat "{self.root}/log"\nexit {docker_exit}\n')
        docker.chmod(0o755)
        env = {**os.environ, "SECRETS_DIR": str(self.secrets), "PATH": f"{self.root}:{os.environ['PATH']}"}
        result = subprocess.run(["bash", str(SCRIPT), *args], env=env, capture_output=True, text=True,
                                input=(self.root / "log").read_text())
        self.output = result.stdout + result.stderr
        for name, value in SECRETS.items():
            if len(value.strip()) > 5 and name != "mongoDbUser":
                self.assertNotIn(value.strip(), self.output)
        return result.returncode

    def test_clean_log(self):
        self.assertEqual(0, self.run_script(PREFIX.format(2) + "all is well", PREFIX.format(1) + "the rabc12x round"))
        self.assertIn("No secrets found", self.output)
        self.assertIn("the-gate-keeper-1: 2 lines since 2026-12-24T10:00:01.5Z", self.output)
        self.assertIn("vapid_private_key: empty", self.output)
        self.assertIn("vapid_subject: empty", self.output)
        self.assertEqual("compose logs --no-color --timestamps --since 24h", (self.root / "args").read_text().strip())

    def test_planted_leaks(self):
        leaks = {
            "api_key": "header=RGAPI-dummy-key;",
            "mongoDbPassword": "mongodb+srv://x:dummy.*Pass[w0rd\\@host",
            "mongoDbConnectionString": "cannot resolve cluster0.dummy.example.net",
            "discordWebhook": "POST /api/webhooks/12/dummyToken failed",
        }
        for name, text in leaks.items():
            with self.subTest(name):
                self.assertEqual(1, self.run_script(PREFIX.format(1) + "ok", PREFIX.format(2) + text, PREFIX.format(3) + text))
                self.assertIn(f"FOUND {name} in 2 lines, first: the-gate-keeper-1 at 2026-12-24T10:00:02.5Z", self.output)
                self.assertEqual(1, self.output.count("FOUND"))
                self.assertNotIn(text, self.output)

    def test_values_are_no_patterns(self):
        self.assertEqual(0, self.run_script("dummyXXPassw"))

    def test_short_value_counts_only_as_a_word(self):
        self.assertEqual(1, self.run_script("login with abc12 failed"))
        self.assertIn("FOUND keycloak_admin_password in 1 lines, first: line 1 (a short value", self.output)

    def test_names_are_only_a_note(self):
        self.assertEqual(0, self.run_script("GET /admin/ gatekeeper"))
        self.assertIn("Note: keycloak_admin in 1 lines", self.output)
        self.assertIn("Note: mongoDbUser in 1 lines", self.output)

    def test_standard_input(self):
        self.assertEqual(1, self.run_script("ok", "RGAPI-dummy-key", args=["-"]))
        self.assertFalse((self.root / "args").exists())

    def test_incomplete_search_is_no_success(self):
        self.assertEqual(2, self.run_script())
        self.assertEqual(2, self.run_script("ok", docker_exit=1))
        self.assertNotEqual(0, self.run_script("RGAPI-dummy-key", docker_exit=1))
        for name in SECRETS:
            (self.secrets / name).unlink()
        self.assertEqual(2, self.run_script("ok"))

    @unittest.skipIf(os.geteuid() == 0, "root reads every file")
    def test_unreadable_secret(self):
        (self.secrets / "api_key").chmod(0)
        self.assertEqual(2, self.run_script("ok"))


if __name__ == "__main__":
    unittest.main()
