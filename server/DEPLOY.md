# Putting the SolidSync server on Fly.io

Run these in PowerShell, from the `solidsync\server` folder. Type secrets yourself; never paste them into a chat or commit them.

## 1. Fly.io (one time)
```
iwr https://fly.io/install.ps1 -useb | iex
fly auth login
```
Add a card in the Fly dashboard (Billing). Then:
```
fly launch --no-deploy --copy-config --name solidsync-YOURNAME
fly volumes create solidsync_data --region syd --size 20
```
Pick a unique name for `YOURNAME`. Keep exactly one disk and one machine: the database is a single file.

## 2. Cloudflare R2 backup bucket (one time)
Cloudflare dashboard -> R2 -> create a bucket named `solidsync-backup`. Then R2 -> Manage API tokens -> create a token with
"Object Read & Write" for that bucket only. Note the Access Key ID, Secret Access Key, and your Account ID.

## 3. Secrets
```
fly secrets set SOLIDSYNC_TEAM_KEY=<a long random sign-up code you choose> R2_BUCKET=solidsync-backup RCLONE_CONFIG_R2_TYPE=s3 RCLONE_CONFIG_R2_PROVIDER=Cloudflare RCLONE_CONFIG_R2_ACL=private RCLONE_CONFIG_R2_ENDPOINT=https://<ACCOUNT_ID>.r2.cloudflarestorage.com RCLONE_CONFIG_R2_ACCESS_KEY_ID=<access key id> RCLONE_CONFIG_R2_SECRET_ACCESS_KEY=<secret access key>
```

## 4. Deploy
```
fly deploy --ha=false
fly status
fly logs
```
The log should say `SolidSync server on http://localhost:8080`, and about a minute later `backup ... done`.
Your address is `https://solidsync-YOURNAME.fly.dev`. Put that in Settings in the add-in (server address).
The first account created becomes the admin, so create yours first.

## Never deleting
- The server has no function that deletes files or versions.
- Backups only add: blobs are copied with `--immutable`, every database snapshot has its own timestamped name, and `rclone copy` never removes anything from the bucket.
- In Cloudflare, add a bucket lock rule (R2 -> bucket -> Settings) so even a stolen token can't delete for 90 days.

## Restoring from the backup
```
fly ssh console
rclone copy r2:solidsync-backup/blobs /data/blobs
rclone copy r2:solidsync-backup/db /tmp/db
```
Then stop the app, copy the newest `/tmp/db/db-*.db` over `/data/solidsync.db`, and start it again.
