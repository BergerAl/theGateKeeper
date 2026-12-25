# The GateKeeper

Is an application for my friends and I where we can compare each other. The aim is to be above the chosen gatekeeper, which will be selected randomly. There is no intend on harassing people, that are below the gatekeeper, it's just there to motivate people. Furthermore there will be a voting system, but it's not decided what it will be. Probably something, that the person has to stream their game to the friends and figure out what could have done better.

## Docker

The app runs as two services, each with its own Dockerfile:

| Service | Contains | Reachable |
| --- | --- | --- |
| `frontend` | nginx with the exported pages (`thegatekeeperfrontend/Dockerfile`, `nginx/conf/default.conf`); no secrets | Host port 8891 |
| `the-gate-keeper` | API, live updates, Riot polling (`TheGatekeeper.Server/Dockerfile`) | Only through `frontend`, which passes on `/api` and `/backendUpdate` |

The frontend image generates its TypeScript types from `TheGatekeeper.Contracts`, so after a change to the contracts
build and deploy both services together.

### Development

`docker-compose.override.yml` is automatically applied on top of `docker-compose.yml` by Docker Compose.

```bash
docker compose up -d --build
```

The app is then at http://localhost:8891. Its login does not work with the local Keycloak: the exported pages contain the
production addresses (`thegatekeeperfrontend/next.config.ts`), so *Login* goes to https://auth.bergeral.me and returns to
https://bergeral.me/. Use the Next dev server to log in locally.

The override also opens the backend itself on http://localhost:8893, for this PC only. The Next dev server and Swagger UI
(http://localhost:8893/swagger) use that port:

```bash
cd thegatekeeperfrontend && npm run dev   # http://localhost:3000, logs in with the Keycloak on port 8892
```

Started from the IDE, the backend uses port 8893 as well, so stop its container first
(`docker compose stop the-gate-keeper`).

### Production (Raspberry Pi)

`docker-compose.prod.yml` must be explicitly provided. `--build` is needed after every `git pull`: without it Compose keeps
using the images it has already built. A container is only replaced when its image changed. `--build` alone keeps
using the base images already on the Raspberry Pi, so now and then run
`docker compose -f docker-compose.yml -f docker-compose.prod.yml build --pull` first to get their security updates.

```bash
docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d --build
```

If the Raspberry Pi runs out of memory while both images build at the same time, build them one after the other first, then
run the command above:

```bash
docker compose -f docker-compose.yml -f docker-compose.prod.yml build the-gate-keeper
docker compose -f docker-compose.yml -f docker-compose.prod.yml build frontend
```

#### Switching from the single container

Up to December 2026 one container served pages and API. The command above also does the switch: `the-gate-keeper` gives up
host port 8891 and the new `frontend` service takes it over. `secrets/`, `.env` and Keycloak do not change.

Checklist for the first deployment:

1. Find out where the reverse proxy in front of the app sends `bergeral.me`: look at the target in its configuration.
   - Host port 8891 (for example `localhost:8891` or the IP address of the Raspberry Pi): nothing to change.
   - The container name (`the-gate-keeper:8080`): change it to `frontend:8080`. This is only possible if the proxy is a
     container in the same Docker network; `docker network ls` and `docker network inspect <name>` (the network whose name
     ends in `my-network`) list its members.
2. Run the command above. `docker compose -f docker-compose.yml -f docker-compose.prod.yml ps` must show `frontend` with
   port 8891 and `the-gate-keeper` without a published port.
3. Open https://bergeral.me/ and log in. You must come back logged in.
4. Check the live updates: in the browser's developer tools, *Network* → *WS*, `backendUpdate` must have status 101.
   Any other result means that the proxy does not pass on WebSocket upgrades.
5. Send one push message from the admin page and check that it arrives on a device that was subscribed before the switch. It
   goes to every subscribed user, so word it accordingly.

To go back, check out commit `07dd00f`, the last one with a single container, and add `--remove-orphans` to the command.
Without it the `frontend` container keeps port 8891. If you changed the proxy target, change it back as well.

### Logs

```bash
docker compose -f docker-compose.yml -f docker-compose.prod.yml logs --since 1h the-gate-keeper
```

- **Levels:** the backend logs from Information up in production and from Debug up in development. Requests are logged from
  Warning up; the access log of `frontend` lists them, without query strings, the usernames in votes, its own health checks and
  delivered `/_next/static/` files.
- **Repeats:** the same warning or error of a background worker or health check is logged once per hour, so an expired Riot
  key shows up as status 401 or 403 once per player and hour. After a whole round without it, a worker logs "A problem logged
  before did not occur again". Health checks do not report this.
- **Size:** Docker keeps at most 5 files of 10 MB per service (`x-logging` in `docker-compose.yml`). The limits apply after the
  next `up -d`, which creates the containers again. This deletes their old logs.
- **Private data:** the backend replaces the values of its secrets, access tokens and stored values in MongoDB errors with
  `***`. This is a safety net: in new code log only ids, never texts, usernames or addresses.

To see more for a while, start the backend with another level: `Verbose`, `Debug`, `Information`, `Warning`, `Error` or
`Fatal`. Any other value, such as `Trace`, stops it at the start. The level then also applies to requests, so usernames in
addresses reach the log. Changing it creates the container again, so its log starts empty. The second command goes back to
normal. Do not put `BACKEND_LOG_LEVEL` into `.env`, or it stays.

```bash
BACKEND_LOG_LEVEL=Debug docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d the-gate-keeper
docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d the-gate-keeper
```

#### Search the logs for secrets

Searches the last 24 hours of all services for the values in `./secrets` and for login tokens. It prints only the name of the
secret file, the service and the number of lines, never the value. `sudo` is needed to read the files.

```bash
sudo scripts/find-secrets-in-logs.sh
```

- `FOUND`: replace that secret, find out what logged it and create the container again to delete its log. Values under 8
  characters, usernames (`mongoDbUser`, `keycloak_admin`) and the public `vapid_public_key` and `vapid_subject` can also be
  there by coincidence or for harmless reasons.
- `SEARCH INCOMPLETE`: something could not be searched, so the result says nothing.
- Not found are encoded values (base64, JSON or percent-encoding) and values that Docker split, which it does every 16 KB in a
  long line. Logs of a container that was created again are gone.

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

Tokens must also contain the user id `sub`. Keycloak 25 and later add it through the client scope `basic`: check that it is a
*Default* scope under *Client scopes*, and that *Client scopes* → *Evaluate* → *Generated access token* shows `sub`.

### 2. Service account for reading users

The backend reads the user list with its own client instead of the master admin:

1. *Clients* → *Create client*, Client ID `thegatekeeper-backend`.
2. *Client authentication* on, *Service accounts roles* on, every other flow off.
3. *Service accounts roles* → *Assign role* → filter by clients → `realm-management` `view-users`.
4. *Credentials* → copy the client secret into `./secrets/keycloak_backend_client_secret`.

`view-users` also lets the backend find out who is an admin, for the push message about new feedback. An admin whose client role
`realm-admin` comes from a group instead of a direct assignment is not found; the realm role `Admin` works in both cases.

### Roles

Admin functions need the realm role `Admin` (or the client role `realm-management` → `realm-admin`).
The backend enforces it; the frontend only hides what a user cannot use.

Frontend routes: `/` standings, `/results/`, `/users/`, `/votes/` and `/feedback/` (logged in), `/admin/` (Admin).

## Tests and CI

```sh
dotnet test --solution TheGatekeeper.sln
```

The tests start the real API pipeline in memory with test-signed tokens; MongoDB, Keycloak and Riot are substitutes.
They do not need the secrets or a network connection.

`.github/workflows/ci.yml` builds and tests the backend, checks NuGet and npm for known vulnerabilities,
generates the contract types, builds the frontend and builds both Docker images (without pushing them).
Dependabot (`.github/dependabot.yml`) opens weekly update PRs for NuGet, npm, Docker and the GitHub Actions.

To build the frontend locally, generate the types first:

```sh
dotnet tool install -g dotnet-typegen --version 7.0.0
dotnet build TheGatekeeper.Contracts -c Release
dotnet-typegen generate -p TheGatekeeper.Contracts
cd thegatekeeperfrontend && npm ci && npm run build
```
