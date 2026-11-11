import express from 'express';
import http from 'node:http';
import path from 'node:path';
import fs from 'node:fs';
import { timingSafeEqual } from 'node:crypto';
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
  `);
  const q = {
    project: db.prepare('SELECT * FROM projects WHERE id = ?'),
    projects: db.prepare('SELECT id, name, created_by AS createdBy, created_at AS createdAt FROM projects ORDER BY id'),
    addProject: db.prepare('INSERT INTO projects VALUES (?, ?, ?, ?)'),
    current: db.prepare('SELECT * FROM versions WHERE project_id = ? AND path_key = ? ORDER BY version DESC LIMIT 1'),
    version: db.prepare('SELECT * FROM versions WHERE project_id = ? AND path_key = ? AND version = ?'),
    currentAll: db.prepare(`SELECT v.* FROM versions v WHERE v.project_id = ? AND v.version =
      (SELECT MAX(version) FROM versions WHERE project_id = v.project_id AND path_key = v.path_key) ORDER BY v.path_key`),
    history: db.prepare('SELECT * FROM versions WHERE project_id = ? AND path_key = ? ORDER BY version DESC'),
    addVersion: db.prepare('INSERT INTO versions VALUES (?, ?, ?, ?, ?, ?, ?, ?)'),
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

  // ---- auth
  const keyBuf = Buffer.from(teamKey);
  const okKey = (k) => {
    const b = Buffer.from(String(k ?? ''));
    return b.length === keyBuf.length && timingSafeEqual(b, keyBuf);
  };
  const okUser = (u) => typeof u === 'string' && /^[\w .@-]{1,64}$/.test(u);

  const fileJson = (v, lock) => ({
    path: v.path, version: v.version, hash: v.hash, size: v.size, author: v.author, updatedAt: v.created_at,
    lockedBy: lock ? lock.user : null, lockExpiresAt: lock ? lock.expires_at : null,
  });

  const app = express();
  app.disable('x-powered-by');
  app.get('/health', (req, res) => res.json({ ok: true }));
  // Public downloads (the add-in zip) so teammates can install from the server's address. Nothing secret goes here.
  app.use(express.static(fileURLToPath(new URL('../public', import.meta.url))));

  app.use('/api', (req, res, next) => {
    if (!okKey(req.get('X-Team-Key'))) return res.status(401).json({ error: 'bad team key' });
    const user = req.get('X-User');
    if (!okUser(user)) return res.status(400).json({ error: 'X-User missing or invalid' });
    req.user = user;
    next();
  });

  app.get('/api/projects', (req, res) => res.json({ projects: q.projects.all() }));
  app.post('/api/projects', express.json(), (req, res) => {
    const { id, name } = req.body ?? {};
    if (typeof id !== 'string' || !/^[a-z0-9][a-z0-9-]{0,39}$/.test(id))
      return res.status(400).json({ error: 'id must be 1-40 chars: a-z, 0-9, -' });
    if (q.project.get(id)) return res.status(409).json({ error: 'project exists' });
    q.addProject.run(id, typeof name === 'string' && name ? name.slice(0, 100) : id, req.user, now());
    res.status(201).json({ id, name: name || id });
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

  P.get('/files', (req, res) => {
    const locks = new Map(q.locks.all(req.pid, now()).map((l) => [l.path_key, l]));
    const files = q.currentAll.all(req.pid).map((v) => fileJson(v, locks.get(v.path_key)));
    res.json({ files, online: online(req.pid), you: req.user, lockMs: LOCK_MS });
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
    const hash = store.put(body);
    if (cur && cur.hash === hash) return res.json({ ...fileJson(cur, lock), unchanged: true });
    const v = { project_id: req.pid, path_key: key, path: cur ? cur.path : p, version: curVersion + 1,
      hash, size: body.length, author: req.user, created_at: now() };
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
    if (cur.hash === old.hash) return res.json({ ...fileJson(cur, lock), unchanged: true });
    const v = { project_id: req.pid, path_key: key, path: cur.path, version: cur.version + 1,
      hash: old.hash, size: old.size, author: req.user, created_at: now() };
    q.addVersion.run(...Object.values(v));
    broadcast(req.pid, { type: 'file.updated', ...fileJson(v, lock), restoredFrom: old.version });
    res.json({ ...fileJson(v, lock), restoredFrom: old.version });
  });

  P.get('/history', (req, res) => {
    const p = needPath(req, res, req.query.path);
    if (!p) return;
    res.json({ versions: q.history.all(req.pid, keyOf(p)).map((v) => fileJson(v, null)) });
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
    }
    res.json({ ok: true });
  });

  P.post('/heartbeat', (req, res) => {
    const t = now();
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
    const user = u.searchParams.get('user');
    const pid = u.searchParams.get('project');
    const key = req.headers['x-team-key'] ?? u.searchParams.get('key');
    if (u.pathname !== '/ws' || !okKey(key) || !okUser(user) || !q.project.get(pid ?? '')) {
      socket.end('HTTP/1.1 401 Unauthorized\r\n\r\n');
      return;
    }
    wss.handleUpgrade(req, socket, head, (ws) => {
      Object.assign(ws, { user, pid, alive: true });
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
