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
- **Missed nights:** the job also runs ten minutes after every start of the Raspberry Pi. If the backup of that day
  already exists, it does nothing.

Only files named like above in `backups/mongodb/` are ever deleted, so the Keycloak dump is safe.

### Set it up on the Raspberry Pi

1. In Atlas, open *Database Access* → *Add New Database User*. Choose password authentication. Under *Specific
   Privileges* add the role `read` for the database `gateKeeper` with an empty collection, then remove the default
   built-in role. The user must have no other role. Use only letters and digits for the name and the password,
   otherwise the job fails and says so.
2. Put the name and the password of this user into `secrets/mongoDbBackupUser` and `secrets/mongoDbBackupPassword`
   and set the file permissions as described above. The host comes from `mongoDbConnectionString`.
3. In the folder of this repository, download the image and install the job:

   ```bash
   docker compose -f docker-compose.backup.yml pull mongodb-backup
   for unit in mongodb-backup.service mongodb-backup.timer; do
     sed "s|@REPO@|$PWD|" "mongodb-backup/systemd/$unit" | sudo tee "/etc/systemd/system/$unit" > /dev/null
   done
   sudo systemctl daemon-reload
   sudo systemctl enable --now mongodb-backup.timer
   ```

   If the Raspberry Pi has been running for more than ten minutes, this also starts the first backup.
4. Run `sudo systemctl start mongodb-backup`, which waits until the backup is done, and check it as described below.

Repeat step 3 if you move the repository folder or if a file in `mongodb-backup/systemd/` changes. To make a second
backup on the same day, rename or delete the file of that day first.

### Check the backup

There is no message when a night fails. Look at it by hand from time to time:

```bash
sudo ls -l backups/mongodb                         # the newest file should have the date of today
systemctl status mongodb-backup                    # "inactive (dead)" is normal, "failed" is not
systemctl list-timers mongodb-backup.timer         # shows the last and the next run
sudo journalctl -u mongodb-backup | grep result=   # one line per run
```

The result line has a fixed form and never contains credentials:

```text
mongodb-backup result=success stored=yes file=gateKeeper-2026-12-23.archive.gz bytes=123456
mongodb-backup result=skipped stored=no reason="the backup of today already exists" file=gateKeeper-2026-12-23.archive.gz
mongodb-backup result=failure stored=no reason="the dump did not finish in time or was killed"
```

`stored` says whether this run stored a new backup. `result=failure stored=yes` means that the backup is fine, but
something after it failed, for example deleting old files. If systemd cannot start the script or has to kill it, there
is no result line. Then systemd itself writes `mongodb-backup.service: Failed with result '...'` to the same log.

### Restore test

A backup counts only after it was restored once. The test restores into an empty MongoDB in a temporary container,
as database `gateKeeper_restore_test`. The container has no network and no credentials, so it cannot change Atlas.

Run it on your PC with Docker Desktop. MongoDB 8.0 does not work on Linux kernels from 6.19 to 7.0.13, so check the
kernel of Docker first:

```powershell
docker info --format "{{.KernelVersion}}"
```

1. On the Raspberry Pi, only root can read the backups. Put a copy that belongs to you into your home folder:

   ```bash
   sudo install -o "$USER" -m 600 backups/mongodb/gateKeeper-2026-12-23.archive.gz ~/
   ```

2. On the PC, in the folder of this repository (these commands work in PowerShell):

   ```powershell
   mkdir backups/mongodb
   scp <user>@<raspberry-pi>:gateKeeper-2026-12-23.archive.gz backups/mongodb/
   docker compose -f docker-compose.backup.yml pull mongodb-restore-test
   docker compose -f docker-compose.backup.yml run --rm mongodb-restore-test gateKeeper-2026-12-23.archive.gz
   ```

   Without a file name it takes the newest backup in the folder.
3. The test prints the number of documents per collection and `Restore test passed`. Compare the numbers with
   *Browse Collections* in Atlas.
4. Delete the copy in your home folder on the Raspberry Pi and the one on the PC. They contain all data.

The last command also works on the Raspberry Pi, with `sudo` in front. Trying it there is optional and harmless, but
MongoDB 8.0 may not start on some Raspberry Pi kernels. The nightly backup does not need a MongoDB server and is not
affected.

A backup must be restored into the same major version of MongoDB. Atlas runs 8.0; after an upgrade there, change
`mongo:8.0` in `docker-compose.backup.yml`, too.

The Keycloak restore test from the plan is still open. Entries and groups refer to Keycloak user ids, so it is needed, too.

### Restore for real

Use this only when the data in Atlas is lost or damaged. Restore into another database first.

1. On the Raspberry Pi, stop the backend, so that nothing is written, and the timer, so that backups of damaged data
   do not replace the good ones:

   ```bash
   docker compose -f docker-compose.yml -f docker-compose.prod.yml stop the-gate-keeper
   sudo systemctl stop mongodb-backup.timer
   ```

2. In Atlas, create a temporary database user, for example `recovery`, with the built-in role *Atlas admin*.
   The user of the nightly backup can only read.
3. Open a shell in a container and unpack the backup there. The host is the part of `secrets/mongoDbConnectionString`
   before the first `/` or `?`.

   ```bash
   sudo docker run --rm -it -v "$PWD/backups/mongodb:/backups:ro" --entrypoint bash mongo:8.0
   # in the container
   gzip -dc /backups/gateKeeper-2026-12-23.archive.gz > /tmp/backup.archive
   uri="mongodb+srv://recovery@<host>/"
   ```

4. Restore into `gateKeeper_recovery`. `mongorestore` asks for the password.

   ```bash
   mongorestore --uri="$uri" --archive=/tmp/backup.archive \
     --nsInclude='gateKeeper.*' --nsFrom='gateKeeper.*' --nsTo='gateKeeper_recovery.*'
   ```

5. Check the collections and some documents of `gateKeeper_recovery` in Atlas. Continue only if they are right.
6. Restore into `gateKeeper`. This replaces the current data:

   ```bash
   mongorestore --uri="$uri" --archive=/tmp/backup.archive --nsInclude='gateKeeper.*' --drop
   ```

   `--drop` deletes each collection that is in the backup right before it is restored. Without it, documents that still
   exist keep their damaged content. Collections that are not in the backup stay as they are. If the command stops
   halfway, run it again.
7. Start the backend and the timer again and check the app:

   ```bash
   docker compose -f docker-compose.yml -f docker-compose.prod.yml start the-gate-keeper
   sudo systemctl start mongodb-backup.timer
   ```

8. In Atlas, delete the user `recovery` and the database `gateKeeper_recovery`.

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

These tests cover the backup scripts on Linux, with stubs for Docker and `mongodump`.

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
