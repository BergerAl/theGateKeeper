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
  vapid_public_key vapid_private_key vapid_subject keycloak_backend_client_secret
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

A nightly job on the Raspberry Pi backs up the `gateKeeper` database from Atlas. Setup, checks, restore test and
recovery are described in [mongodb-backup/README.md](mongodb-backup/README.md).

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

The scripts of the MongoDB backup have their own tests, which CI runs as well. They need Linux with bash and Python, but no Docker:

```sh
python3 -m unittest discover -s mongodb-backup/tests
```

`.github/workflows/ci.yml` builds and tests the backend, checks NuGet and npm for known vulnerabilities,
generates the contract types, builds the frontend and builds the Docker image (without pushing it).
Dependabot (`.github/dependabot.yml`) opens weekly update PRs for NuGet, npm, Docker and the GitHub Actions.

To build the frontend locally, generate the types first:

```sh
dotnet tool install -g dotnet-typegen --version 7.0.0
dotnet build TheGatekeeper.Contracts -c Release
dotnet-typegen generate -p TheGatekeeper.Contracts
cd thegatekeeperfrontend && npm ci && npm run build
```
