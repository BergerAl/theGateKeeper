# The GateKeeper

Is an application for my friends and I where we can compare each other. The aim is to be above the chosen gatekeeper, which will be selected randomly. There is no intend on harassing people, that are below the gatekeeper, it's just there to motivate people. Furthermore there will be a voting system, but it's not decided what it will be. Probably something, that the person has to stream their game to the friends and figure out what could have done better.

## Push messages

Log in and click the bell at the top. The messages go to one device per user: the one where you turned on the bell last.

- **iPhone and iPad:** this needs iOS or iPadOS 16.4 or later, and GateKeeper on the home screen. Open the page in Safari, tap
  *Share* → *Add to Home Screen*, open GateKeeper from there, log in and tap the bell.
- **Brave on a computer:** turn on *Use Google services for push messaging* in `brave://settings/privacy` and restart Brave.
- **Notifications are blocked:** click the icon to the left of the address, open the permissions for this site and set
  *Notifications* to *Allow*. Then click the bell again.
- **Private windows:** push messages do not work there. Use a normal window.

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
host port 8891 and the new `frontend` service takes it over. `.env` does not change.

Before you run it:

- Create `secrets/grafana_otlp_auth`, or the backend does not start. The file may be empty, see [Set it up](#set-it-up).
- Check in Keycloak that the tokens contain the audience `thegatekeeper-api` and the user id `sub`, see
  [Audience for the API](#1-audience-for-the-api). Without them the pages open, but calls that need a login answer `401`.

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
- For `grafana_otlp_auth` it also searches for the token inside the value.
- `SEARCH INCOMPLETE`: something could not be searched, so the result says nothing.
- Not found are encoded values (base64, JSON or percent-encoding) and values that Docker split, which it does every 16 KB in a
  long line. Logs of a container that was created again are gone.

### Grafana Cloud

The backend also sends its log to Grafana Cloud, so that you can search it from anywhere and get an e-mail when something
breaks. It works without: if Grafana Cloud cannot be reached or the token is wrong, the app runs as usual, the Docker log
stays complete, and one line there says `Logs do not reach Grafana Cloud`.

**What leaves the Raspberry Pi:** the lines of the Docker log of `the-gate-keeper` from Information up, with the time, the part
of the code, the trace id and, for errors, the stack trace. That includes the Riot names of the players and ids of users, groups, recipes,
places and feedback reports. Texts of reports, request addresses, usernames and secrets do not, see
"Private data" above. If a push service cannot be reached, its host name and port can be in the error, but not the private part of
the address or the keys of the device. The logs of the other services stay at home. The nightly backup, once installed, sends its
result line.

**Amount:** expect less than 10 MB per day, even while MongoDB or Riot is down. The free tier takes 50 GB per month and keeps
the lines for 14 days (as of December 2026).

#### Set it up

1. In Grafana Cloud open your stack, find the card *OpenTelemetry* and click *Configure*. Create a token there. The page then shows
   `OTEL_EXPORTER_OTLP_HEADERS` with `Authorization=Basic ` and a long value. Copy the part after `Basic `.
   Then check the token in the Grafana Cloud Portal under *Security* → *Access Policies*: its policy needs the scope `logs:write`, and
   the token shows when it expires. Note that date, because after it nothing arrives any more (rule 2 below then reports it).
2. Put it into `secrets/grafana_otlp_auth`, with an editor, so that it does not end up in the history of your shell.
   **The file must exist, also if you do not use Grafana Cloud: then leave it empty.** Without it the backend container does not
   start.
   - PC: create the file in the folder `secrets`, without the ending `.txt`.
   - Raspberry Pi:

     ```bash
     sudo touch secrets/grafana_otlp_auth
     sudo chown root:1654 secrets/grafana_otlp_auth && sudo chmod 640 secrets/grafana_otlp_auth
     sudo nano secrets/grafana_otlp_auth
     ```

3. Compare `OTEL_EXPORTER_OTLP_ENDPOINT` on the page with the address in `docker-compose.yml`. If yours is another one, add
   `GRAFANA_OTLP_ENDPOINT=<address>` to `.env`.
4. Start the app as usual (`up -d --build`) and look at the log. The first line says whether the log is sent, and as which
   environment: `Production` on the Raspberry Pi, `Development` on a PC with `docker-compose.override.yml`. The alerts below ignore
   `Development`. Started from the IDE, the backend sends nothing.
5. In Grafana open *Explore*, choose the data source whose name ends in `-logs`, switch to *Code* and run
   `{service_name="the-gate-keeper"}`.

#### Alerts

First a contact point: *Alerts & IRM* → *Alerting* → *Notification configuration* → *Contact points* → add one, integration *Email*, your address, *Test*, save.
The test e-mail must arrive.

Then two rules under *Alert rules* → *New alert rule*. Settings for both: the data source from above, *Code*, query option
*Type* `Instant`, condition *is above* `0`, a folder `GateKeeper`, an evaluation group that runs every 5 minutes, pending period
`0s` (none), *No data* → *Normal*, *Error* → *Keep Last State* (a short problem inside Grafana then sends no e-mail), your contact
point.

**Rule 1, `GateKeeper error`:** one error is enough. It looks back 70 minutes, because the same error of a background worker is
logged only once per hour. So it stays active while the problem lasts, and ends about 70 minutes after the last error. While it is
active, a second, different error sends no new e-mail: look at all errors of the last hours in *Explore*, not only at the first.

```logql
sum(count_over_time({service_name=~"the-gate-keeper|mongodb-backup"} | deployment_environment_name="Production" | severity_text=~"Error|Fatal" !~ `^(Fetching the .* failed|Riot .* lookup failed) with status 40[13]|Riot API returned status code 40[13]` [70m]))
```

The part after `!~` leaves out the messages about an expired Riot key. Remove it if you want to be told about that as well.

**Rule 2, `GateKeeper backup missing`:** no backup was stored for more than a day. Create it after the first backup line has arrived
(`{service_name="mongodb-backup"}`). It also reports when the Raspberry Pi is off or the token has expired. The backup is a service of
its own: this rule and everything here about backup lines apply only once it is installed.

```logql
absent_over_time({service_name="mongodb-backup"} | deployment_environment_name="Production" |~ `result=(success|skipped) |stored=yes` [26h])
```

`skipped` counts, because it means that a good backup of the day already exists. So does `stored=yes` with `result=failure`: that
backup exists, and rule 1 reports what is wrong with it.

Check rule 2 in *Explore* with *Type* `Instant`: after the first backup line the query must show nothing. With `xyz` instead of
everything between the two backticks it must show `1`.

The names of the labels follow the
[Grafana documentation](https://grafana.com/docs/loki/latest/get-started/labels/modify-default-labels/), which turns `service.name` into
`service_name`. The environment stands behind the braces, because it is found there both as a label and as a field of the line. If a query finds nothing, open a line in *Explore* and compare its labels and fields. Menus in Grafana Cloud can
have slightly different names.

#### Try it

This starts a second backend for a moment with a setting that is missing on purpose. It logs one error and stops. The running app
does not notice, and nothing is changed or stored:

```bash
docker compose -f docker-compose.yml -f docker-compose.prod.yml run --rm -e KeycloakAdmin__BaseUrl= the-gate-keeper
```

1. The output ends with `Unhandled exception` and `The BaseUrl field is required`.
2. After a few seconds `Hosting failed to start` is in *Explore*, with the type and stack trace of the exception in its fields.
3. After at most about 5 minutes, plus a short wait of Grafana for further alerts, the e-mail arrives. About 70 minutes later comes one that says it is resolved.

On the PC leave out both `-f` options: the error arrives as `Development` and must not cause an e-mail.

To see that the app runs without Grafana Cloud, start it with an address that does not exist. The app must work, and the log shows
`Logs do not reach Grafana Cloud` once. The second command goes back to normal:

```bash
GRAFANA_OTLP_ENDPOINT=https://grafana.invalid/otlp docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d the-gate-keeper
docker compose -f docker-compose.yml -f docker-compose.prod.yml up -d the-gate-keeper
```

#### Normal lines

- `Failed to determine the https port for redirect.` once after a start (Warning): the reverse proxy handles https.
- Status 401 or 403 from Riot, once per player and hour: the Riot key has expired.
- Status 429 while fetching match IDs (Warning): the rate limit of Riot is reached, the next round tries again.
- `A problem logged before did not occur again in a whole round`: good news.
- `Application is shutting down...` and `... is shutting down` when the container is replaced or stopped. If it is stopped while it is still
  starting, `Hosting failed to start` can follow.

`Grafana Cloud refused ... lines` is not normal: these lines are only in the Docker log.

After an outage of Grafana Cloud or the internet connection, the lines of the outage can be missing there. The backend keeps at most
about 2000 lines and gives up on them after about ten minutes. The Docker log has them.

#### Replace the token or switch it off

- **Replace:** create a new token as in step 1, replace the content of `secrets/grafana_otlp_auth` and restart the backend
  (`docker compose -f docker-compose.yml -f docker-compose.prod.yml restart the-gate-keeper`). When new lines arrive, delete the old
  token in the Grafana Cloud Portal under *Security* → *Access Policies*. The backup reads the file on every run.
- **Switch off:** empty the file (`sudo truncate -s 0 secrets/grafana_otlp_auth`), restart the backend, and pause both alert rules,
  or rule 2 reports a missing backup.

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
| `grafana_otlp_auth` | Sending the log to Grafana Cloud, see [Grafana Cloud](#grafana-cloud) |
| `keycloak_admin`, `keycloak_admin_password` | Bootstrap admin of the Keycloak container only; the backend no longer uses them |

`discordWebhook`, `grafana_otlp_auth` and the three `vapid_*` files may be empty: Discord messages, sending the log or web push
are then off. Set all three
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
  vapid_public_key vapid_private_key vapid_subject keycloak_backend_client_secret grafana_otlp_auth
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

Frontend routes: `/` standings, `/results/`, `/users/`, `/votes/` and `/feedback/` (logged in), `/recipes/` and `/places/`
(members of a group and Admin), `/admin/` (Admin).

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
generates the contract types, builds the frontend and builds both Docker images (without pushing them).
Dependabot (`.github/dependabot.yml`) opens weekly update PRs for NuGet, npm, Docker and the GitHub Actions.

To build the frontend locally, generate the types first:

```sh
dotnet tool install -g dotnet-typegen --version 7.0.0
dotnet build TheGatekeeper.Contracts -c Release
dotnet-typegen generate -p TheGatekeeper.Contracts
cd thegatekeeperfrontend && npm ci && npm run build
```
