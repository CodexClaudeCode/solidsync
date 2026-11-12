# SolidSync

[![Watch the SolidSync how-to video](docs/video-thumb.jpg)](https://github.com/CodexClaudeCode/solidsync/raw/main/docs/SolidSync-how-to.mp4)

**[Watch the 90-second how-to](https://github.com/CodexClaudeCode/solidsync/raw/main/docs/SolidSync-how-to.mp4)**: what the panel shows, how to lock, edit, save and release a part, and how to install it.

"Dropbox that understands SOLIDWORKS" for small teams: cloud sync, automatic edit locks, and a teammate's saved part reloading in your assembly within seconds.

```
server/   Node 22.13+ (Express + ws + built-in node:sqlite). Files stored by SHA-256 on disk.
addin/    SOLIDWORKS add-in, C# / .NET Framework 4.8, built with the csc.exe that ships with Windows.
```

## 1. Run the server

```bash
cd server
npm install
npm test                                  # 7 tests
SOLIDSYNC_TEAM_KEY=pick-a-long-secret npm start   # PowerShell: $env:SOLIDSYNC_TEAM_KEY="..."; npm start
```

Environment variables: `SOLIDSYNC_TEAM_KEY` (required), `PORT` (default 8080), `SOLIDSYNC_DATA` (default `server/data`).
For use over the internet, put it behind HTTPS (e.g. Caddy or a cloud host); the team key travels in a header.

## 2. Build and register the add-in (Windows, SOLIDWORKS installed)

```bat
addin\build.cmd
```
Then right-click `addin\register.cmd` and choose **Run as administrator** (one time; `register.cmd /u` removes it).
Restart SOLIDWORKS, or tick **SolidSync** under Tools > Add-ins. A SolidSync tab appears in the task pane.
Set `SOLIDWORKS_DIR` if SOLIDWORKS isn't in `C:\Program Files\SOLIDWORKS Corp\SOLIDWORKS`.

## 3. Use it

In the SolidSync pane click **Settings**:
- **Account:** server URL, email and password. First time, tick *Create a new account* and also enter your name and the team's **sign-up code** (the server prints it on first start and keeps it in `server/teamkey.txt`). The first account becomes the admin.
- **Project:** a project id (e.g. `go-kart`), its **project password** and the local folder. If the project doesn't exist you're asked to create it as an encrypted project.

**Encryption:** files are encrypted on each PC (AES-256-CBC + HMAC-SHA256, key from the project password via PBKDF2, 200k rounds) before upload. The server stores only ciphertext and never sees the project password, so the host can't read the files. File names, versions and who's editing stay visible (locks need them). If everyone forgets the project password the server copies can't be recovered.

**Accounts:** passwords are hashed with scrypt on the server; the add-in stores only a session token and the project password, both protected with Windows DPAPI. Admins can list and remove users (`GET/DELETE /auth/users`).

- Files you don't hold the lock for are read-only. Start editing one (or click **Lock**) and SolidSync takes the lock and makes it editable. If a teammate has it, you get told who.
- Saving uploads the file. Teammates get it within seconds; if it's open in their SOLIDWORKS it reloads.
- Closing the file (or **Release**) gives the lock back once the upload is done. Locks expire 2 minutes after a PC crashes or goes offline.
- If two people changed the same file, the server's version wins and yours is kept next to it as `Name.conflict-<you>-<time>.SLDPRT`.
- New files saved from SOLIDWORKS into the folder upload automatically. Files copied in with Explorer need **Upload new files**.
- Settings: `%APPDATA%\SolidSync\config.json` (team key encrypted with Windows DPAPI). Log: `%APPDATA%\SolidSync\log.txt`.
  Sync state: `<project folder>\.solidsync\state.json`.

## API (server)

`POST /auth/register {email,password,name,teamCode}` and `POST /auth/login {email,password}` return a session token. All `/api` calls need `Authorization: Bearer <token>`; the user's name comes from the account. Uploads of encrypted projects send `chash` (a keyed content id); `GET /api/projects/:pid/meta` returns the project's public salt and password check.

| Call | Does |
|---|---|
| `GET/POST /api/projects` | list / create `{id}` |
| `GET /api/projects/:pid/files` | latest version of each file, who has it locked, who's online |
| `GET /api/projects/:pid/file?path=&version=` | download |
| `PUT /api/projects/:pid/file?path=&baseVersion=` | upload raw bytes. 423 locked by someone else, 409 out of date, same bytes = no new version |
| `GET /api/projects/:pid/history?path=` | all versions |
| `POST /lock {path, version?}` · `DELETE /lock?path=` · `POST /heartbeat` | locks (2 min, extended by heartbeat) |
| `WS /ws?user=&project=` (key in `X-Team-Key` header or `key=`) | `hello`, `presence`, `file.updated`, `lock.changed` |

## Not in V1

Deleting/renaming files doesn't sync. No per-project membership (any account can open any project it knows the password of). The dev scripts in `server/dev` (`bob-cad.ps1`, `bob.mjs`) only work on unencrypted projects.
