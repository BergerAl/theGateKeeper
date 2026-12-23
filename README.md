# The GateKeeper

Is an application for my friends and I where we can compare each other. The aim is to be above the chosen gatekeeper, which will be selected randomly. There is no intend on harassing people, that are below the gatekeeper, it's just there to motivate people. Furthermore there will be a voting system, but it's not decided what it will be. Probably something, that the person has to stream their game to the friends and figure out what could have done better.

## Docker

### Development

`docker-compose.override.yml` is automatically applied on top of `docker-compose.yml` by Docker Compose.

```bash
docker compose up -d
```

### Production (Raspberry Pi)

`docker-compose.prod.yml` must be explicitly provided.

```bash
docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d
```

### Keycloak version

The Keycloak image is pinned through `KEYCLOAK_VERSION` in a `.env` file next to `docker-compose.yml`
(the file is gitignored). Keycloak migrates its database on upgrade and cannot downgrade, so start with the
version you run today. On the Raspberry Pi, before pulling anything:

```bash
# version of the Keycloak container that is running now
docker ps --filter "ancestor=quay.io/keycloak/keycloak:latest" --format '{{.ID}}' \
  | xargs docker inspect --format '{{ index .Config.Labels "org.opencontainers.image.version" }}'
echo "KEYCLOAK_VERSION=<that version>" > .env
```

Raise the version deliberately afterwards and read the Keycloak upgrade notes first.

### Restore Keycloak from a dump

A fresh Keycloak database starts empty. To seed it from `./backups/keycloak_dump_utf8.sql` (a `pg_dump` of the
`keycloak` database), add `docker-compose.restore.yml`. Postgres only runs the dump when the volume is empty,
so remove the volume first. This deletes the current Keycloak data.

```bash
docker compose down -v
# locally (the override is no longer applied automatically once -f is given)
docker compose -f docker-compose.yml -f docker-compose.override.yml -f docker-compose.restore.yml up -d keycloak keycloak-db
# on the Raspberry Pi
docker compose -f docker-compose.yml -f docker-compose.prod.yml -f docker-compose.restore.yml up -d
```

Afterwards start without `docker-compose.restore.yml` as usual. `KEYCLOAK_VERSION` must be at least the version
the dump was taken from.

The backend container listens on port 8080 inside the container (it runs as a non-root user);
the host port stays 8891, so a reverse proxy in front of it needs no change.

### Secrets

Every file below must exist in `./secrets/` (one value per file, no quotes):

| File | Used for |
| --- | --- |
| `api_key` | Riot API key. Read at startup: after replacing it, restart the backend container. |
| `mongoDbConnectionString`, `mongoDbUser`, `mongoDbPassword` | MongoDB Atlas |
| `mongoDbBackupUser`, `mongoDbBackupPassword` | Read-only Atlas user of the nightly backup (see below); the backend does not use them |
| `discordWebhook` | Discord notifications |
| `vapid_public_key`, `vapid_private_key`, `vapid_subject` | Web push |
| `keycloak_backend_client_secret` | Secret of the Keycloak client `thegatekeeper-backend` (see below) |
| `keycloak_admin`, `keycloak_admin_password` | Bootstrap admin of the Keycloak container only; the backend no longer uses them |

`discordWebhook` and the three `vapid_*` files may be empty: Discord messages or web push are then off. Set all three
VAPID values or none. The backend refuses to start without the MongoDB values or the Riot key.

#### File permissions

Docker compose mounts each file with the owner and mode it has on the host. The containers do not run as root:
the backend runs as UID 1654 (`APP_UID` of the .NET images), Keycloak as UID 1000 in group 0. A file only its owner can
read (mode 600) is unreadable for them, and the backend stops at startup because the secrets are empty.

Give each container read access through its group, without making the files world-readable:

```bash
cd secrets
# backend
sudo chown root:1654 api_key mongoDbConnectionString mongoDbUser mongoDbPassword discordWebhook \
  vapid_public_key vapid_private_key vapid_subject keycloak_backend_client_secret \
  mongoDbBackupUser mongoDbBackupPassword
# Keycloak (its user is in group 0)
sudo chown root:0 keycloak_admin keycloak_admin_password
sudo chmod 640 *
```

Check from inside the running backend that every secret can be read (prints nothing when all are fine):

```bash
docker compose exec the-gate-keeper sh -c 'for f in /run/secrets/*; do [ -r "$f" ] || echo "unreadable: $f"; done'
```

On Windows (Docker Desktop) the files are readable for every container and nothing needs to change.

## MongoDB backup

Every night at 03:30 (Europe/Berlin) a systemd timer on the Raspberry Pi runs `mongodb-backup/backup.sh`. It dumps the
whole `gateKeeper` database from Atlas into `backups/mongodb/gateKeeper-<date>.archive.gz`.

- **Kept files:** the last three nights and the last three Sundays, at most six files. A Sunday can be one of the last
  three nights, then there are fewer. Missing nights do not count, so old files stay until newer ones replace them.
- **Safe order:** the dump goes to a temporary file, is checked, and only then gets its name. Older files are deleted
  after that. A failed or incomplete dump changes nothing.
- **Missed nights:** the job also runs ten minutes after every start of the Raspberry Pi. A second run on the same day
  replaces the file of that day.
- **Failure message:** when the job fails, hangs or cannot start, systemd runs `mongodb-backup/notify-failure.sh`, which
  posts to the channel of the secret `discordWebhook`. If the secret is empty, the failure is only in the system log.
  Without an internet connection it keeps trying for 20 hours. While the Raspberry Pi is off, no message can arrive.

Only files named like above in `backups/mongodb/` are ever deleted, so the Keycloak dump is safe.

### Set it up on the Raspberry Pi

1. In Atlas, open *Database Access* → *Add New Database User*. Choose password authentication, remove the default
   built-in role, and under *Specific Privileges* add the role `read` for the database `gateKeeper` with an empty
   collection. Do not give it any other role.
2. Put the name and the password of this user into `secrets/mongoDbBackupUser` and `secrets/mongoDbBackupPassword`
   and set the file permissions as described above. The host comes from `mongoDbConnectionString`.
3. In the folder of this repository, download the image and install the job:

   ```bash
   docker compose -f docker-compose.backup.yml pull mongodb-backup
   for unit in mongodb-backup.service mongodb-backup-failed.service mongodb-backup.timer; do
     sed "s|@REPO@|$PWD|" "mongodb-backup/systemd/$unit" | sudo tee "/etc/systemd/system/$unit" > /dev/null
   done
   sudo systemctl daemon-reload
   sudo systemctl enable --now mongodb-backup.timer
   ```

   If the Raspberry Pi has been running for more than ten minutes, this also starts the first backup.
4. Check the result:

   ```bash
   sudo systemctl start mongodb-backup   # runs a backup now and waits for it
   journalctl -u mongodb-backup -n 20    # ends with "stored backups/mongodb/..."
   sudo ls -l backups/mongodb
   systemctl list-timers mongodb-backup.timer
   ```

5. Check that a message reaches Discord. This posts a test message saying that the job could not start or was aborted:
   `sudo systemctl start mongodb-backup-failed`

Repeat step 3 if you move the repository folder. Start the job through `systemctl`, not through the script directly:
only then you get a message when it fails.

### Restore test

A backup counts only after it was restored once. The test restores into an empty MongoDB in a temporary container,
as database `gateKeeper_restore_test`. The container has no network and no credentials, so it cannot change Atlas.

```bash
sudo mongodb-backup/restore-test.sh                                                  # newest backup
sudo mongodb-backup/restore-test.sh backups/mongodb/gateKeeper-2026-12-20.archive.gz # a certain one
```

It prints the number of documents per collection. Compare them with *Browse Collections* in Atlas. The container is
deleted afterwards.

The test starts a MongoDB server, which the backup itself does not need. MongoDB 5.0 and newer does not run on a
Raspberry Pi 4, and version 8.0 is reported to crash on some Raspberry Pi 5 systems. If it does not start, copy the
backup file to your PC and run the same script there, on Windows in Git Bash with Docker Desktop (without `sudo`).
`MONGO_RESTORE_TEST_IMAGE=mongo:<version>` selects another image. Use the major version that Atlas shows, or newer.

## Keycloak setup

The backend validates every access token (signature, issuer, audience, expiry). Two things must exist in the
`thegatekeeper` realm.

### 1. Audience for the API

Tokens of the frontend client must contain the audience `thegatekeeper-api`
(`Authentication:Audience` in `appsettings.json`):

1. *Clients* → `gateKeeperAppfrontEndClient` → *Client scopes* → `gateKeeperAppfrontEndClient-dedicated`.
2. *Configure a new mapper* → *Audience*.
3. Name `thegatekeeper-api`, *Included Custom Audience* `thegatekeeper-api`, *Add to access token* on.

Without it every authenticated call answers `401`.

### 2. Service account for reading users

The backend reads the user list with its own client instead of the master admin:

1. *Clients* → *Create client*, Client ID `thegatekeeper-backend`.
2. *Client authentication* on, *Service accounts roles* on, every other flow off.
3. *Service accounts roles* → *Assign role* → filter by clients → `realm-management` `view-users`.
4. *Credentials* → copy the client secret into `./secrets/keycloak_backend_client_secret`.

### Roles

Admin functions need the realm role `Admin` (or the client role `realm-management` → `realm-admin`).
The backend enforces it; the frontend only hides what a user cannot use.

Frontend routes: `/` standings, `/results/`, `/users/` and `/votes/` (logged in), `/admin/` (Admin).

## Tests and CI

```sh
dotnet test --solution TheGatekeeper.sln
```

The tests start the real API pipeline in memory with test-signed tokens; MongoDB, Keycloak and Riot are substitutes.
They do not need the secrets or a network connection.

```sh
python3 -m unittest discover -s mongodb-backup/tests
```

These tests cover the backup scripts on Linux, with stubs for Docker, `mongodump`, systemd and Discord.

`.github/workflows/ci.yml` builds and tests the backend, tests the backup scripts, checks NuGet and npm for known vulnerabilities,
generates the contract types, builds the frontend and builds the Docker image (without pushing it).
Dependabot (`.github/dependabot.yml`) opens weekly update PRs for NuGet, npm, Docker and the GitHub Actions.

To build the frontend locally, generate the types first:

```sh
dotnet tool install -g dotnet-typegen --version 7.0.0
dotnet build TheGatekeeper.Contracts -c Release
dotnet-typegen generate -p TheGatekeeper.Contracts
cd thegatekeeperfrontend && npm ci && npm run build
```
