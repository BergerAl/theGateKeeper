# MongoDB backup

Every night at 03:30 (Europe/Berlin) a systemd timer on the Raspberry Pi runs `mongodb-backup/backup.sh`. It dumps the
whole `gateKeeper` database from Atlas into `backups/mongodb/gateKeeper-<date>.archive.gz`.
All commands here run in the main folder of the repository.

- **Kept files:** the last three nights and the last three Sundays, at most six files. A Sunday can be one of the last
  three nights, then there are fewer. Missing nights do not count, so old files stay until newer ones replace them.
- **Safe order:** the dump goes to a temporary file, is checked, and only then gets its name. Older files are deleted
  after that. A failed or incomplete dump changes nothing.
- **Missed nights:** the job also runs ten minutes after every start of the Raspberry Pi. If the backup of that day
  already exists and is not damaged, it makes no new one.
- **Sudden loss of data:** if a new backup is less than half the size of the largest existing one, it is stored, but
  nothing is deleted and the job fails until you act, see "When the job fails". There can then be more than six files.

Only files named like above in `backups/mongodb/` are ever deleted, so the Keycloak dump is safe.
If the clock of the Raspberry Pi once ran ahead, files dated in the future are ignored and never deleted; delete them
by hand.

## Set it up on the Raspberry Pi

1. In Atlas, open *Database Access* → *Add New Database User*. Choose password authentication. Under *Specific
   Privileges* add the role `read` for the database `gateKeeper` with an empty collection, then remove the default
   built-in role. The user must have no other role. Use only letters and digits for the name and the password,
   otherwise the job fails and says so.
2. Put the name and the password of this user into `secrets/mongoDbBackupUser` and `secrets/mongoDbBackupPassword`
   (one value per file, no quotes). The host comes from `mongoDbConnectionString`. Make the files readable for the
   container, which has the same user as the backend (see [File permissions](../README.md#file-permissions)):

   ```bash
   sudo chown root:1654 secrets/mongoDbBackupUser secrets/mongoDbBackupPassword
   sudo chmod 640 secrets/mongoDbBackupUser secrets/mongoDbBackupPassword
   ```

3. Download the image and install the job:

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

Before you check out a version without the folder `mongodb-backup/`, such as `07dd00f`, stop the timer with
`sudo systemctl disable --now mongodb-backup.timer`. There are no backups until you return to a version with the folder and run
`sudo systemctl enable --now mongodb-backup.timer`.

## Check the backup

Grafana Cloud can send you an e-mail when a night fails or no backup arrives, see "Results in Grafana Cloud". To look at it
by hand:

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

`stored` says whether this run stored a new backup. If systemd cannot start the script or has to kill it, there
is no result line. Then systemd itself writes `mongodb-backup.service: Failed with result '...'` to the same log.

### Results in Grafana Cloud

After the result line is in the log, the job sends the same line to Grafana Cloud with `curl`, as service `mongodb-backup`. It
uses the token of the backend in `secrets/grafana_otlp_auth`; without that file, or with an empty one, nothing is sent. If
sending fails, the log says `this result did not reach Grafana Cloud`; the backup and the exit code do not change. Nothing has
to be installed again: the timer uses the files in this folder. Only check that `curl --version` works.

If the script never ran or was killed, nothing is sent. The alert for a missing backup in the
[main README](../README.md#grafana-cloud) covers this case.

To send a line without waiting for the night, run `sudo systemctl start mongodb-backup`. If the backup of today exists, this
sends `result=skipped`.

## When the job fails

The unit fails with exit code 1 if there is no good backup of today. The reason is in the result line or in the lines
above it. With exit code 2 there is a backup of today, but something needs your attention:

- **`old backups could not be deleted`:** the next run tries again.
- **`the backup of today is less than half the size of ...`:** check the data in Atlas first and delete nothing before that.
  - **Data was lost:** the larger, older files are the good ones. Keep them and follow "Restore for real".
  - **You made the data smaller on purpose:** only then delete the larger, older files by hand. The job then works as
    usual again.

## Restore test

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

2. On the PC (these commands work in PowerShell):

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

This test does not cover Keycloak. Entries and groups refer to Keycloak user ids, so a full recovery also needs a working backup
of Keycloak, and restoring that has not been tested yet.

## Restore for real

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
7. Start the backend again and check the app:

   ```bash
   docker compose -f docker-compose.yml -f docker-compose.prod.yml start the-gate-keeper
   ```

   Only when the app shows the right data, replace the backup of today, which may contain the damaged data. If there is
   no file of today, skip the first command. The log must show `result=success` before you start the timer again:

   ```bash
   sudo rm backups/mongodb/gateKeeper-<today>.archive.gz
   sudo systemctl start mongodb-backup
   sudo journalctl -u mongodb-backup | grep result= | tail -n 1
   sudo systemctl start mongodb-backup.timer
   ```

8. In Atlas, delete the user `recovery` and the database `gateKeeper_recovery`.

## Tests

```bash
python3 -m unittest discover -s mongodb-backup/tests
```

They run on Linux without Docker, with stubs for Docker and the MongoDB programs.
