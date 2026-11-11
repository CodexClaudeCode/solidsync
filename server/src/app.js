import express from 'express';
import http from 'node:http';
import path from 'node:path';
import fs from 'node:fs';
import { timingSafeEqual, randomBytes, scryptSync, createHash } from 'node:crypto';
import { fileURLToPath } from 'node:url';
import { DatabaseSync } from 'node:sqlite';
import { WebSocketServer } from 'ws';
import { blobStore } from './storage.js';

export const LOCK_MS = 120_000;

// Windows paths: case-insensitive, either slash. Returns the display path or null if unsafe.
export function normPath(p) {
  if (typeof p !== 'string' || p.length === 0 || p.length > 400) return null;
  const parts = p.replace(/\\/g, '/').split('/');
  // '' catches leading '/', '//' and trailing '/'; ':' catches drive letters and NTFS streams
  if (parts.some((s) => s === '' || s === '.' || s === '..' || /[\x00-\x1f:*?"<>|]/.test(s))) return null;
  return parts.join('/');
}
const keyOf = (p) => p.toLowerCase();

const SESSION_MS = 90 * 86_400_000;
const sha256 = (s) => createHash('sha256').update(s).digest('hex');

// teamKey is the sign-up code: only people who know it can create an account.
export function createApp({ teamKey, dataDir, now = Date.now }) {
  if (!teamKey) throw new Error('teamKey required');
  fs.mkdirSync(dataDir, { recursive: true });
  const store = blobStore(path.join(dataDir, 'blobs'));
  const db = new DatabaseSync(path.join(dataDir, 'solidsync.db'));
  db.exec(`
    PRAGMA journal_mode = WAL;
    CREATE TABLE IF NOT EXISTS projects (id TEXT PRIMARY KEY, name TEXT NOT NULL, created_by TEXT, created_at INTEGER);
    CREATE TABLE IF NOT EXISTS versions (
      project_id TEXT, path_key TEXT, path TEXT, version INTEGER, hash TEXT, size INTEGER, author TEXT, created_at INTEGER,
      PRIMARY KEY (project_id, path_key, version));
    CREATE TABLE IF NOT EXISTS locks (project_id TEXT, path_key TEXT, path TEXT, user TEXT, expires_at INTEGER,
      PRIMARY KEY (project_id, path_key));
    CREATE TABLE IF NOT EXISTS users (id INTEGER PRIMARY KEY, email TEXT UNIQUE NOT NULL, name TEXT UNIQUE NOT NULL COLLATE NOCASE,
      salt TEXT NOT NULL, pass_hash TEXT NOT NULL, is_admin INTEGER NOT NULL DEFAULT 0, created_at INTEGER);
    CREATE TABLE IF NOT EXISTS sessions (token_hash TEXT PRIMARY KEY, user_id INTEGER NOT NULL, created_at INTEGER);
    CREATE TABLE IF NOT EXISTS drafts (project_id TEXT, path_key TEXT, path TEXT, n INTEGER, hash TEXT, size INTEGER,
      author TEXT, created_at INTEGER, PRIMARY KEY (project_id, path_key, author, n));
    CREATE TABLE IF NOT EXISTS milestones (id INTEGER PRIMARY KEY, project_id TEXT, name TEXT, created_by TEXT, created_at INTEGER, files TEXT);
    CREATE TABLE IF NOT EXISTS comments (id INTEGER PRIMARY KEY, project_id TEXT, path_key TEXT, path TEXT, author TEXT,
      created_at INTEGER, body TEXT, to_users TEXT);
    CREATE TABLE IF NOT EXISTS previews (project_id TEXT, path_key TEXT, version INTEGER, hash TEXT, PRIMARY KEY (project_id, path_key, version));
  `);
  // columns added later: older databases get them here. chash = the client's content id (a keyed hash, so the server
  // learns nothing about the plaintext); salt/check = per-project encryption parameters (public by design).
  for (const sql of ['ALTER TABLE versions ADD COLUMN chash TEXT', 'ALTER TABLE versions ADD COLUMN meta TEXT',
    'ALTER TABLE versions ADD COLUMN note TEXT', 'ALTER TABLE versions ADD COLUMN deleted INTEGER NOT NULL DEFAULT 0',
    'ALTER TABLE projects ADD COLUMN salt TEXT',
    'ALTER TABLE projects ADD COLUMN "check" TEXT']) {
    try { db.exec(sql); } catch { /* already there */ }
  }
  const q = {
    project: db.prepare('SELECT * FROM projects WHERE id = ?'),
    projects: db.prepare('SELECT id, name, created_by AS createdBy, created_at AS createdAt FROM projects ORDER BY id'),
    addProject: db.prepare('INSERT INTO projects (id, name, created_by, created_at, salt, "check") VALUES (?, ?, ?, ?, ?, ?)'),
    userByEmail: db.prepare('SELECT * FROM users WHERE email = ?'),
    userById: db.prepare('SELECT * FROM users WHERE id = ?'),
    userByName: db.prepare('SELECT id FROM users WHERE name = ?'),
    userCount: db.prepare('SELECT COUNT(*) AS n FROM users'),
    users: db.prepare('SELECT email, name, is_admin AS isAdmin, created_at AS createdAt FROM users ORDER BY id'),
    addUser: db.prepare('INSERT INTO users (email, name, salt, pass_hash, is_admin, created_at) VALUES (?, ?, ?, ?, ?, ?)'),
    delUser: db.prepare('DELETE FROM users WHERE id = ?'),
    setPass: db.prepare('UPDATE users SET salt = ?, pass_hash = ? WHERE id = ?'),
    addSession: db.prepare('INSERT INTO sessions VALUES (?, ?, ?)'),
    session: db.prepare('SELECT user_id, created_at FROM sessions WHERE token_hash = ?'),
    delSession: db.prepare('DELETE FROM sessions WHERE token_hash = ?'),
    delUserSessions: db.prepare('DELETE FROM sessions WHERE user_id = ?'),
    delUserLocks: db.prepare('DELETE FROM locks WHERE user = ?'),
    setMeta: db.prepare('UPDATE versions SET meta = ? WHERE project_id = ? AND path_key = ? AND version = ? AND author = ?'),
    current: db.prepare('SELECT * FROM versions WHERE project_id = ? AND path_key = ? ORDER BY version DESC LIMIT 1'),
    version: db.prepare('SELECT * FROM versions WHERE project_id = ? AND path_key = ? AND version = ?'),
    currentAll: db.prepare(`SELECT v.* FROM versions v WHERE v.project_id = ? AND v.version =
      (SELECT MAX(version) FROM versions WHERE project_id = v.project_id AND path_key = v.path_key) ORDER BY v.path_key`),
    history: db.prepare('SELECT * FROM versions WHERE project_id = ? AND path_key = ? ORDER BY version DESC'),
    addVersion: db.prepare('INSERT INTO versions (project_id, path_key, path, version, hash, size, author, created_at, chash, deleted) VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?)'),
    setNote: db.prepare('UPDATE versions SET note = ? WHERE project_id = ? AND path_key = ? AND version = ? AND author = ?'),
    addDraft: db.prepare(`INSERT INTO drafts VALUES (?, ?, ?, (SELECT COALESCE(MAX(n), 0) + 1 FROM drafts WHERE project_id = ? AND path_key = ? AND author = ?), ?, ?, ?, ?)
      RETURNING n`),
    drafts: db.prepare('SELECT n, size, created_at AS createdAt FROM drafts WHERE project_id = ? AND path_key = ? AND author = ? ORDER BY n DESC'),
    draft: db.prepare('SELECT * FROM drafts WHERE project_id = ? AND path_key = ? AND author = ? AND n = ?'),
    addMilestone: db.prepare('INSERT INTO milestones (project_id, name, created_by, created_at, files) VALUES (?, ?, ?, ?, ?)'),
    milestones: db.prepare('SELECT id, name, created_by AS createdBy, created_at AS createdAt, files FROM milestones WHERE project_id = ? ORDER BY id DESC'),
    addComment: db.prepare('INSERT INTO comments (project_id, path_key, path, author, created_at, body, to_users) VALUES (?, ?, ?, ?, ?, ?, ?)'),
    comments: db.prepare('SELECT id, author, created_at AS createdAt, body, to_users AS toUsers FROM comments WHERE project_id = ? AND path_key = ? ORDER BY id'),
    commentCounts: db.prepare('SELECT path_key, COUNT(*) AS n FROM comments WHERE project_id = ? GROUP BY path_key'),
    setPreview: db.prepare('INSERT OR REPLACE INTO previews VALUES (?, ?, ?, ?)'),
    preview: db.prepare('SELECT hash FROM previews WHERE project_id = ? AND path_key = ? AND version = ?'),
    lock: db.prepare('SELECT * FROM locks WHERE project_id = ? AND path_key = ? AND expires_at > ?'),
    locks: db.prepare('SELECT * FROM locks WHERE project_id = ? AND expires_at > ?'),
    setLock: db.prepare('INSERT OR REPLACE INTO locks VALUES (?, ?, ?, ?, ?)'),
    delLock: db.prepare('DELETE FROM locks WHERE project_id = ? AND path_key = ?'),
    extendLocks: db.prepare('UPDATE locks SET expires_at = ? WHERE project_id = ? AND user = ? AND expires_at > ?'),
    userLocks: db.prepare('SELECT path FROM locks WHERE project_id = ? AND user = ? AND expires_at > ?'),
    expired: db.prepare('SELECT * FROM locks WHERE expires_at <= ?'),
  };

  // ---- presence (in memory: who has a live socket or heartbeated recently)
  const sockets = new Set();
  const lastSeen = new Map(); // `${pid}\n${user}` -> ms
  const online = (pid) => {
    const users = new Set([...sockets].filter((s) => s.pid === pid).map((s) => s.user));
    for (const [k, t] of lastSeen) {
      const [p, u] = k.split('\n');
      if (p === pid && now() - t < LOCK_MS) users.add(u);
    }
    return [...users].sort();
  };
  const broadcast = (pid, msg) => {
    const data = JSON.stringify(msg);
    for (const s of sockets) if (s.pid === pid && s.readyState === 1) s.send(data);
  };
  const sendTo = (pid, names, msg) => {
    const data = JSON.stringify(msg);
    for (const s of sockets) if (s.pid === pid && names.includes(s.user) && s.readyState === 1) s.send(data);
  };

  // Which files each person has open right now (reported with their heartbeat; expires like presence does).
  const opens = new Map(); // `${pid}\n${user}` -> { keys: Set, paths: string[], t }
  const openBy = (pid, key) => {
    const who = [];
    for (const [k, o] of opens) {
      const [p, u] = k.split('\n');
      if (p === pid && now() - o.t < LOCK_MS && o.keys.has(key)) who.push(u);
    }
    return who.sort();
  };
  // People waiting for a lock to be released ("ask to release"): told when it frees up.
  const waiting = new Map(); // `${pid}\n${key}` -> Set(user)
  const nudged = new Map();  // `${from}\n${pid}\n${key}` -> ms, to avoid spamming
  const freed = (pid, key, display) => {
    const k = `${pid}\n${key}`;
    const w = waiting.get(k);
    if (!w) return;
    waiting.delete(k);
    sendTo(pid, [...w], { type: 'lock.free', path: display, to: [...w] });
  };

  // ---- auth
  const keyBuf = Buffer.from(teamKey);
  const okKey = (k) => {
    const b = Buffer.from(String(k ?? ''));
    return b.length === keyBuf.length && timingSafeEqual(b, keyBuf);
  };
  const okUser = (u) => typeof u === 'string' && /^[\w .@-]{1,64}$/.test(u);
  const okEmail = (e) => typeof e === 'string' && e.length <= 120 && /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(e);
  const hashPass = (pw, salt) => scryptSync(pw, salt, 64).toString('hex');
  const passOk = (pw, user) => {
    const a = Buffer.from(hashPass(pw, user.salt), 'hex'), b = Buffer.from(user.pass_hash, 'hex');
    return a.length === b.length && timingSafeEqual(a, b);
  };
  const newSession = (userId) => {
    const token = randomBytes(32).toString('base64url');
    q.addSession.run(sha256(token), userId, now());
    return token;
  };
  // Returns the account behind a bearer token, or undefined.
  const userOfToken = (token) => {
    if (!token) return undefined;
    const s = q.session.get(sha256(token));
    if (!s || now() - s.created_at > SESSION_MS) return undefined;
    return q.userById.get(s.user_id);
  };
  const bearer = (h) => (/^Bearer (\S+)$/.exec(h ?? '') || [])[1];

  // Throttle password guessing: 8 failures per email+address per 10 minutes.
  const fails = new Map();
  const throttled = (k) => (fails.get(k) ?? []).filter((t) => now() - t < 600_000).length >= 8;
  const noteFail = (k) => fails.set(k, [...(fails.get(k) ?? []).filter((t) => now() - t < 600_000), now()]);

  const fileJson = (v, lock) => ({
    path: v.path, version: v.version, hash: v.chash || v.hash, size: v.size, author: v.author, updatedAt: v.created_at,
    lockedBy: lock ? lock.user : null, lockExpiresAt: lock ? lock.expires_at : null,
  });

  const app = express();
  app.disable('x-powered-by');
  app.get('/health', (req, res) => res.json({ ok: true }));
  // Public downloads (the add-in zip) so teammates can install from the server's address. Nothing secret goes here.
  app.use(express.static(fileURLToPath(new URL('../public', import.meta.url))));

  // ---- accounts
  const A = express.Router();
  app.use('/auth', express.json(), A);
  const sessionJson = (u, token) => ({ token, email: u.email, name: u.name, isAdmin: !!u.is_admin });

  // Creating an account needs the team's sign-up code. The first account becomes the admin.
  A.post('/register', (req, res) => {
    const { email, password, name, teamCode } = req.body ?? {};
    if (!okKey(teamCode)) return res.status(403).json({ error: 'wrong sign-up code' });
    if (!okEmail(email)) return res.status(400).json({ error: 'enter a valid email address' });
    if (typeof password !== 'string' || password.length < 8 || password.length > 200) return res.status(400).json({ error: 'password must be 8-200 characters' });
    if (!okUser(name)) return res.status(400).json({ error: 'name: 1-64 letters, numbers, spaces or . _ - @' });
    const mail = email.trim().toLowerCase();
    if (q.userByEmail.get(mail)) return res.status(409).json({ error: 'that email already has an account' });
    if (q.userByName.get(name)) return res.status(409).json({ error: 'that name is taken' });
    const salt = randomBytes(16).toString('hex');
    const info = q.addUser.run(mail, name, salt, hashPass(password, salt), q.userCount.get().n === 0 ? 1 : 0, now());
    res.status(201).json(sessionJson(q.userById.get(Number(info.lastInsertRowid)), newSession(Number(info.lastInsertRowid))));
  });

  A.post('/login', (req, res) => {
    const { email, password } = req.body ?? {};
    const k = `${req.ip}|${String(email).toLowerCase()}`;
    if (throttled(k)) return res.status(429).json({ error: 'too many attempts, try again in a few minutes' });
    const u = typeof email === 'string' && typeof password === 'string' ? q.userByEmail.get(email.trim().toLowerCase()) : undefined;
    if (!u || !passOk(password, u)) { noteFail(k); return res.status(401).json({ error: 'wrong email or password' }); }
    res.json(sessionJson(u, newSession(u.id)));
  });

  A.use((req, res, next) => {
    const u = userOfToken(bearer(req.get('Authorization')));
    if (!u) return res.status(401).json({ error: 'not signed in' });
    req.account = u;
    next();
  });
  A.get('/me', (req, res) => res.json(sessionJson(req.account, null)));
  A.post('/logout', (req, res) => { q.delSession.run(sha256(bearer(req.get('Authorization')))); res.json({ ok: true }); });
  A.post('/password', (req, res) => {
    const { oldPassword, newPassword } = req.body ?? {};
    if (typeof oldPassword !== 'string' || !passOk(oldPassword, req.account)) return res.status(401).json({ error: 'wrong current password' });
    if (typeof newPassword !== 'string' || newPassword.length < 8 || newPassword.length > 200) return res.status(400).json({ error: 'password must be 8-200 characters' });
    const salt = randomBytes(16).toString('hex');
    q.setPass.run(salt, hashPass(newPassword, salt), req.account.id);
    q.delUserSessions.run(req.account.id); // sign out everywhere, then back in here
    res.json(sessionJson(req.account, newSession(req.account.id)));
  });
  // The sign-up code, so an admin can invite people from the add-in.
  A.get('/invite', (req, res) => req.account.is_admin ? res.json({ code: teamKey }) : res.status(403).json({ error: 'admins only' }));
  A.get('/users', (req, res) => req.account.is_admin ? res.json({ users: q.users.all() }) : res.status(403).json({ error: 'admins only' }));
  // Removing someone signs them out, frees their locks and stops them reconnecting. Admins only.
  A.delete('/users', (req, res) => {
    if (!req.account.is_admin) return res.status(403).json({ error: 'admins only' });
    const u = q.userByEmail.get(String(req.query.email ?? '').toLowerCase());
    if (!u) return res.status(404).json({ error: 'no such user' });
    if (u.id === req.account.id) return res.status(400).json({ error: "you can't remove yourself" });
    q.delUserSessions.run(u.id);
    q.delUserLocks.run(u.name);
    for (const k of [...opens.keys()]) if (k.endsWith(`\n${u.name}`)) opens.delete(k);
    q.delUser.run(u.id);
    for (const s of sockets) if (s.account === u.id) s.terminate();
    res.json({ ok: true });
  });

  app.use('/api', (req, res, next) => {
    const u = userOfToken(bearer(req.get('Authorization')));
    if (!u) return res.status(401).json({ error: 'not signed in' });
    req.user = u.name; // the name comes from the account, so nobody can act as someone else
    next();
  });

  app.get('/api/projects', (req, res) => res.json({ projects: q.projects.all() }));
  app.post('/api/projects', express.json(), (req, res) => {
    const { id, name, salt, check } = req.body ?? {};
    if (typeof id !== 'string' || !/^[a-z0-9][a-z0-9-]{0,39}$/.test(id))
      return res.status(400).json({ error: 'id must be 1-40 chars: a-z, 0-9, -' });
    const b64 = (s, max) => typeof s === 'string' && s.length <= max && /^[A-Za-z0-9+/=_-]+$/.test(s);
    if ((salt != null || check != null) && !(b64(salt, 64) && b64(check, 400))) return res.status(400).json({ error: 'bad encryption parameters' });
    if (q.project.get(id)) return res.status(409).json({ error: 'project exists' });
    q.addProject.run(id, typeof name === 'string' && name ? name.slice(0, 100) : id, req.user, now(), salt ?? null, check ?? null);
    res.status(201).json({ id, name: name || id, encrypted: salt != null });
  });

  const P = express.Router({ mergeParams: true });
  app.use('/api/projects/:pid', (req, res, next) => {
    if (!q.project.get(req.params.pid)) return res.status(404).json({ error: 'no such project' });
    req.pid = req.params.pid;
    next();
  }, P);

  const needPath = (req, res, raw) => {
    const p = normPath(raw);
    if (!p) res.status(400).json({ error: 'invalid path' });
    return p;
  };

  // Encryption parameters (public): a member derives the key from the project password + this salt and checks it against `check`.
  P.get('/meta', (req, res) => {
    const pr = q.project.get(req.pid);
    res.json({ id: pr.id, salt: pr.salt ?? null, check: pr.check ?? null });
  });

  P.get('/files', (req, res) => {
    const locks = new Map(q.locks.all(req.pid, now()).map((l) => [l.path_key, l]));
    const notes = new Map(q.commentCounts.all(req.pid).map((c) => [c.path_key, c.n]));
    const all = q.currentAll.all(req.pid);
    const files = all.filter((v) => !v.deleted).map((v) => ({ ...fileJson(v, locks.get(v.path_key)), openBy: openBy(req.pid, v.path_key),
      notes: notes.get(v.path_key) ?? 0 }));
    // deleted files (their history is kept): clients move their local copy aside
    const deleted = all.filter((v) => v.deleted).map((v) => ({ path: v.path, version: v.version, author: v.author, deletedAt: v.created_at }));
    res.json({ files, deleted, online: online(req.pid), you: req.user, lockMs: LOCK_MS });
  });

  P.get('/file', (req, res) => {
    const p = needPath(req, res, req.query.path);
    if (!p) return;
    const v = req.query.version
      ? q.version.get(req.pid, keyOf(p), Number(req.query.version))
      : q.current.get(req.pid, keyOf(p));
    if (!v) return res.status(404).json({ error: 'not found' });
    res.set({ 'X-Version': String(v.version), 'X-Hash': v.hash, 'Content-Type': 'application/octet-stream' });
    res.sendFile(store.pathOf(v.hash));
  });

  // shortcut: whole upload is buffered in memory; fine for CAD parts, stream to disk if files pass ~500 MB
  P.put('/file', express.raw({ type: () => true, limit: '500mb' }), (req, res) => {
    const p = needPath(req, res, req.query.path);
    if (!p) return;
    const key = keyOf(p);
    const base = Number(req.query.baseVersion);
    if (!Number.isInteger(base) || base < 0) return res.status(400).json({ error: 'baseVersion required' });
    // No awaits from here on: check-then-insert is atomic on Node's single thread.
    const lock = q.lock.get(req.pid, key, now());
    if (lock && lock.user !== req.user) return res.status(423).json({ error: `locked by ${lock.user}`, lockedBy: lock.user });
    const cur = q.current.get(req.pid, key);
    const curVersion = cur ? cur.version : 0;
    if (base !== curVersion) return res.status(409).json({ error: 'out of date', version: curVersion });
    const body = Buffer.isBuffer(req.body) ? req.body : Buffer.alloc(0);
    // Encrypted projects send a keyed content id (chash): re-encrypting the same file gives different bytes, so "unchanged" is judged on it.
    const chash = typeof req.query.chash === 'string' && /^[0-9a-f]{64}$/.test(req.query.chash) ? req.query.chash : null;
    const hash = store.put(body);
    if (cur && !cur.deleted && (cur.chash || cur.hash) === (chash || hash)) return res.json({ ...fileJson(cur, lock), unchanged: true });
    const v = { project_id: req.pid, path_key: key, path: cur ? cur.path : p, version: curVersion + 1,
      hash, size: body.length, author: req.user, created_at: now(), chash, deleted: 0 };
    q.addVersion.run(...Object.values(v));
    broadcast(req.pid, { type: 'file.updated', ...fileJson(v, lock) });
    res.json(fileJson(v, lock));
  });

  // Make an old version the newest one again (rollback). Same bytes, new version number, so everyone syncs it.
  P.post('/restore', express.json(), (req, res) => {
    const p = needPath(req, res, req.body?.path);
    if (!p) return;
    const key = keyOf(p);
    const lock = q.lock.get(req.pid, key, now());
    if (lock && lock.user !== req.user) return res.status(423).json({ error: `locked by ${lock.user}`, lockedBy: lock.user });
    const old = q.version.get(req.pid, key, Number(req.body.version));
    if (!old) return res.status(404).json({ error: 'no such version' });
    const cur = q.current.get(req.pid, key);
    if (old.deleted) return res.status(400).json({ error: 'that version is a deletion; pick an earlier one' });
    if (cur.hash === old.hash && !cur.deleted) return res.json({ ...fileJson(cur, lock), unchanged: true });
    const v = { project_id: req.pid, path_key: key, path: cur.path, version: cur.version + 1,
      hash: old.hash, size: old.size, author: req.user, created_at: now(), chash: old.chash, deleted: 0 };
    q.addVersion.run(...Object.values(v));
    broadcast(req.pid, { type: 'file.updated', ...fileJson(v, lock), restoredFrom: old.version });
    res.json({ ...fileJson(v, lock), restoredFrom: old.version });
  });

  P.get('/history', (req, res) => {
    const p = needPath(req, res, req.query.path);
    if (!p) return;
    res.json({ versions: q.history.all(req.pid, keyOf(p)).map((v) => ({ ...fileJson(v, null), meta: v.meta ?? null,
      note: v.note ?? null, deleted: !!v.deleted, hasPreview: !!q.preview.get(req.pid, v.path_key, v.version) })) });
  });

  const b64ok = (s, max) => typeof s === 'string' && s.length > 0 && s.length <= max && /^[A-Za-z0-9+/=]+$/.test(s);
  // Locked by someone else -> sends 423 and returns true.
  const lockedByOther = (req, res, key) => {
    const lock = q.lock.get(req.pid, key, now());
    if (lock && lock.user !== req.user) { res.status(423).json({ error: `locked by ${lock.user}`, lockedBy: lock.user }); return true; }
    return false;
  };
  const addVersionFrom = (pid, key, display, from, user, deleted) => {
    const cur = q.current.get(pid, key);
    const v = { project_id: pid, path_key: key, path: cur ? cur.path : display, version: (cur ? cur.version : 0) + 1,
      hash: from.hash, size: from.size, author: user, created_at: now(), chash: from.chash, deleted: deleted ? 1 : 0 };
    q.addVersion.run(...Object.values(v));
    return v;
  };

  // A short note on your own version ("what I did"). Encrypted by the client in encrypted projects.
  P.post('/note', express.text({ type: () => true, limit: '64kb' }), (req, res) => {
    const p = needPath(req, res, req.query.path);
    if (!p) return;
    if (!b64ok(req.body, 60_000)) return res.status(400).json({ error: 'note must be base64' });
    const r = q.setNote.run(req.body, req.pid, keyOf(p), Number(req.query.version), req.user);
    if (r.changes === 0) return res.status(403).json({ error: 'you can only add notes to your own versions' });
    broadcast(req.pid, { type: 'note.changed', path: p });
    res.json({ ok: true });
  });

  // Delete for everyone. Nothing is erased: a "deleted" version is added and older versions can be restored.
  P.post('/delete', express.json(), (req, res) => {
    const p = needPath(req, res, req.body?.path);
    if (!p) return;
    const key = keyOf(p);
    if (lockedByOther(req, res, key)) return;
    const cur = q.current.get(req.pid, key);
    if (!cur || cur.deleted) return res.status(404).json({ error: 'no such file' });
    const v = addVersionFrom(req.pid, key, p, cur, req.user, true);
    q.delLock.run(req.pid, key);
    broadcast(req.pid, { type: 'file.updated', ...fileJson(v, null), deleted: true });
    res.json({ ...fileJson(v, null), deleted: true });
  });

  // Rename: the new name starts with the same content (history of the old name is kept under the old name).
  P.post('/rename', express.json(), (req, res) => {
    const p = needPath(req, res, req.body?.path);
    const to = p && needPath(req, res, req.body?.to);
    if (!p || !to) return;
    const key = keyOf(p), toKey = keyOf(to);
    if (key === toKey) return res.status(400).json({ error: 'same name' });
    if (lockedByOther(req, res, key) || lockedByOther(req, res, toKey)) return;
    const cur = q.current.get(req.pid, key);
    if (!cur || cur.deleted) return res.status(404).json({ error: 'no such file' });
    const target = q.current.get(req.pid, toKey);
    if (target && !target.deleted) return res.status(409).json({ error: `${to} already exists` });
    const nv = addVersionFrom(req.pid, toKey, to, cur, req.user, false);
    const dv = addVersionFrom(req.pid, key, p, cur, req.user, true);
    q.delLock.run(req.pid, key);
    broadcast(req.pid, { type: 'file.updated', ...fileJson(nv, null) });
    broadcast(req.pid, { type: 'file.updated', ...fileJson(dv, null), deleted: true, renamedTo: nv.path });
    res.json({ ...fileJson(nv, null), renamedFrom: cur.path });
  });

  // Draft saves: kept safe on the server but only visible to their author, until published as a normal version.
  P.put('/draft', express.raw({ type: () => true, limit: '500mb' }), (req, res) => {
    const p = needPath(req, res, req.query.path);
    if (!p) return;
    const key = keyOf(p);
    const lock = q.lock.get(req.pid, key, now());
    if (!lock || lock.user !== req.user) return res.status(423).json({ error: 'lock the file first', lockedBy: lock ? lock.user : null });
    const body = Buffer.isBuffer(req.body) ? req.body : Buffer.alloc(0);
    const hash = store.put(body);
    const { n } = q.addDraft.get(req.pid, key, lock.path, req.pid, key, req.user, hash, body.length, req.user, now());
    res.json({ path: lock.path, n });
  });
  P.get('/drafts', (req, res) => {
    const p = needPath(req, res, req.query.path);
    if (!p) return;
    res.json({ drafts: q.drafts.all(req.pid, keyOf(p), req.user) });
  });
  P.get('/draft', (req, res) => {
    const p = needPath(req, res, req.query.path);
    if (!p) return;
    const d = q.draft.get(req.pid, keyOf(p), req.user, Number(req.query.n));
    if (!d) return res.status(404).json({ error: 'not found' });
    res.set('Content-Type', 'application/octet-stream');
    res.sendFile(store.pathOf(d.hash));
  });

  // Milestones: a named snapshot of every file's current version, downloadable later as a set.
  P.post('/milestones', express.json(), (req, res) => {
    const name = typeof req.body?.name === 'string' ? req.body.name.trim() : '';
    if (!name || name.length > 80) return res.status(400).json({ error: 'name: 1-80 characters' });
    const files = Object.fromEntries(q.currentAll.all(req.pid).filter((v) => !v.deleted).map((v) => [v.path, v.version]));
    const info = q.addMilestone.run(req.pid, name, req.user, now(), JSON.stringify(files));
    broadcast(req.pid, { type: 'milestone', name, by: req.user });
    res.status(201).json({ id: Number(info.lastInsertRowid), name, files });
  });
  P.get('/milestones', (req, res) => {
    res.json({ milestones: q.milestones.all(req.pid).map((m) => ({ ...m, files: JSON.parse(m.files) })) });
  });

  // Notes on a file. The text is encrypted by the client; `to` (names) get a notification.
  P.post('/comments', express.json({ limit: '128kb' }), (req, res) => {
    const p = needPath(req, res, req.body?.path);
    if (!p) return;
    if (!b64ok(req.body.body, 100_000)) return res.status(400).json({ error: 'body must be base64' });
    const to = Array.isArray(req.body.to) ? [...new Set(req.body.to.filter(okUser))].slice(0, 50) : [];
    const cur = q.current.get(req.pid, keyOf(p));
    q.addComment.run(req.pid, keyOf(p), cur ? cur.path : p, req.user, now(), req.body.body, JSON.stringify(to));
    broadcast(req.pid, { type: 'comment', path: cur ? cur.path : p, from: req.user, to });
    res.status(201).json({ ok: true });
  });
  P.get('/comments', (req, res) => {
    const p = needPath(req, res, req.query.path);
    if (!p) return;
    res.json({ comments: q.comments.all(req.pid, keyOf(p)).map((c) => ({ ...c, toUsers: JSON.parse(c.toUsers) })) });
  });

  // 3D previews (an STL the add-in exports on save, encrypted like the file) for the web viewer.
  P.put('/preview', express.raw({ type: () => true, limit: '200mb' }), (req, res) => {
    const p = needPath(req, res, req.query.path);
    if (!p) return;
    const v = q.version.get(req.pid, keyOf(p), Number(req.query.version));
    if (!v) return res.status(404).json({ error: 'no such version' });
    if (v.author !== req.user) return res.status(403).json({ error: 'only the author adds a preview' });
    q.setPreview.run(req.pid, keyOf(p), v.version, store.put(Buffer.isBuffer(req.body) ? req.body : Buffer.alloc(0)));
    res.json({ ok: true });
  });
  P.get('/preview', (req, res) => {
    const p = needPath(req, res, req.query.path);
    if (!p) return;
    const key = keyOf(p);
    const version = req.query.version ? Number(req.query.version) : q.current.get(req.pid, key)?.version;
    const pv = q.preview.get(req.pid, key, version);
    if (!pv) return res.status(404).json({ error: 'no preview for that version' });
    res.set({ 'Content-Type': 'application/octet-stream', 'X-Version': String(version) });
    res.sendFile(store.pathOf(pv.hash));
  });

  // Optional change details for a version (the feature list), written by the person who saved it. Encrypted by the
  // client in encrypted projects, so the server just stores text it can't read.
  P.post('/meta', express.text({ type: () => true, limit: '2mb' }), (req, res) => {
    const p = needPath(req, res, req.query.path);
    if (!p) return;
    const body = typeof req.body === 'string' ? req.body : '';
    if (!body || !/^[A-Za-z0-9+/=]+$/.test(body)) return res.status(400).json({ error: 'meta must be base64' });
    const r = q.setMeta.run(body, req.pid, keyOf(p), Number(req.query.version), req.user);
    res.json({ ok: r.changes > 0 });
  });

  // "Ask to release": nudges whoever holds the lock and remembers to tell you when it's free.
  P.post('/nudge', express.json(), (req, res) => {
    const p = needPath(req, res, req.body?.path);
    if (!p) return;
    const key = keyOf(p);
    const lock = q.lock.get(req.pid, key, now());
    if (!lock) return res.status(409).json({ error: 'nobody has it locked' });
    if (lock.user === req.user) return res.status(400).json({ error: "you're the one editing it" });
    const w = waiting.get(`${req.pid}\n${key}`) ?? new Set();
    w.add(req.user);
    waiting.set(`${req.pid}\n${key}`, w);
    const nk = `${req.user}\n${req.pid}\n${key}`;
    if (now() - (nudged.get(nk) ?? 0) > 60_000) {
      nudged.set(nk, now());
      sendTo(req.pid, [lock.user], { type: 'nudge', path: lock.path, from: req.user, to: [lock.user] });
    }
    res.json({ holder: lock.user });
  });

  P.post('/lock', express.json(), (req, res) => {
    const p = needPath(req, res, req.body?.path);
    if (!p) return;
    const key = keyOf(p);
    const lock = q.lock.get(req.pid, key, now());
    if (lock && lock.user !== req.user) return res.status(423).json({ error: `locked by ${lock.user}`, lockedBy: lock.user });
    // Optional: refuse a lock on a stale copy, so nobody starts editing an old version.
    const cur = q.current.get(req.pid, key);
    if (cur && Number.isInteger(req.body.version) && req.body.version < cur.version)
      return res.status(409).json({ error: 'your copy is out of date', version: cur.version });
    const expiresAt = now() + LOCK_MS;
    q.setLock.run(req.pid, key, cur ? cur.path : p, req.user, expiresAt);
    if (!lock) broadcast(req.pid, { type: 'lock.changed', path: cur ? cur.path : p, user: req.user });
    res.json({ path: p, user: req.user, expiresAt });
  });

  P.delete('/lock', (req, res) => {
    const p = needPath(req, res, req.query.path);
    if (!p) return;
    const lock = q.lock.get(req.pid, keyOf(p), now());
    if (lock && lock.user !== req.user) return res.status(423).json({ error: `locked by ${lock.user}`, lockedBy: lock.user });
    if (lock) {
      q.delLock.run(req.pid, keyOf(p));
      broadcast(req.pid, { type: 'lock.changed', path: lock.path, user: null });
      freed(req.pid, keyOf(p), lock.path);
    }
    res.json({ ok: true });
  });

  P.post('/heartbeat', express.json(), (req, res) => {
    const t = now();
    const reported = Array.isArray(req.body?.open) ? req.body.open.slice(0, 300).map(normPath).filter(Boolean) : [];
    const ok = `${req.pid}\n${req.user}`;
    const before = [...(opens.get(ok)?.keys ?? [])].sort().join('|');
    const keys = new Set(reported.map(keyOf));
    opens.set(ok, { keys, t });
    if ([...keys].sort().join('|') !== before) broadcast(req.pid, { type: 'open.changed' });
    q.extendLocks.run(t + LOCK_MS, req.pid, req.user, t);
    const k = `${req.pid}\n${req.user}`;
    const wasOnline = online(req.pid).includes(req.user);
    lastSeen.set(k, t);
    if (!wasOnline) broadcast(req.pid, { type: 'presence', online: online(req.pid) });
    res.json({ locks: q.userLocks.all(req.pid, req.user, t).map((l) => l.path), online: online(req.pid) });
  });

  app.use((err, req, res, next) => {
    if (err.type === 'entity.too.large') return res.status(413).json({ error: 'file too large' });
    console.error(err);
    res.status(500).json({ error: 'server error' });
  });

  // ---- server + websocket
  const server = http.createServer(app);
  const wss = new WebSocketServer({ noServer: true });
  server.on('upgrade', (req, socket, head) => {
    const u = new URL(req.url, 'http://x');
    const pid = u.searchParams.get('project');
    // the token travels in a header, never in the URL (URLs end up in logs)
    const account = userOfToken(bearer(req.headers.authorization));
    if (u.pathname !== '/ws' || !account || !q.project.get(pid ?? '')) {
      socket.end('HTTP/1.1 401 Unauthorized\r\n\r\n');
      return;
    }
    const user = account.name;
    wss.handleUpgrade(req, socket, head, (ws) => {
      Object.assign(ws, { user, pid, alive: true, account: account.id });
      sockets.add(ws);
      ws.on('pong', () => { ws.alive = true; });
      ws.on('close', () => {
        sockets.delete(ws);
        broadcast(pid, { type: 'presence', online: online(pid) });
      });
      ws.send(JSON.stringify({ type: 'hello', you: user, online: online(pid) }));
      broadcast(pid, { type: 'presence', online: online(pid) });
    });
  });

  // Expire locks (crashed PCs) and drop dead sockets.
  const sweep = () => {
    for (const l of q.expired.all(now())) {
      q.delLock.run(l.project_id, l.path_key);
      broadcast(l.project_id, { type: 'lock.changed', path: l.path, user: null, expired: true });
      freed(l.project_id, l.path_key, l.path);
    }
  };
  const timer = setInterval(() => {
    sweep();
    for (const s of sockets) {
      if (!s.alive) { s.terminate(); continue; }
      s.alive = false;
      s.ping();
    }
  }, 15_000);
  timer.unref();
  server.on('close', () => { clearInterval(timer); wss.close(); db.close(); });

  return { server, sweep };
}
