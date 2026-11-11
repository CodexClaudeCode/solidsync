import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { WebSocket as WS } from 'ws';
import { createApp, normPath, LOCK_MS } from '../src/app.js';

const KEY = 'test-code';
let clock = 1_800_000_000_000;
let base, server, sweep, dataDir;
const tokens = {}; // name -> session token

async function register(name, email = `${name}@example.com`, password = 'correct horse battery') {
  const res = await fetch(`${base}/auth/register`, { method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email, password, name, teamCode: KEY }) });
  const body = await res.json();
  if (res.status === 201) tokens[name] = body.token;
  return { status: res.status, body };
}

before(async () => {
  dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'solidsync-'));
  ({ server, sweep } = createApp({ teamKey: KEY, dataDir, now: () => clock }));
  await new Promise((r) => server.listen(0, r));
  base = `http://127.0.0.1:${server.address().port}`;
  for (const n of ['alice', 'bob', 'carol']) await register(n);
  await api('alice', 'POST', '/api/projects', { id: 'demo' });
});
after(async () => {
  const closed = new Promise((r) => server.close(r)); // 'close' also closes the db, which Windows needs before rm
  server.closeAllConnections();
  await closed;
  fs.rmSync(dataDir, { recursive: true, force: true });
});

async function api(user, method, url, body, token = tokens[user]) {
  const raw = Buffer.isBuffer(body);
  const res = await fetch(base + url, {
    method,
    headers: { ...(token ? { Authorization: `Bearer ${token}` } : {}), ...(body && !raw ? { 'Content-Type': 'application/json' } : {}) },
    body: body === undefined ? undefined : raw ? body : JSON.stringify(body),
  });
  const ct = res.headers.get('content-type') || '';
  return { status: res.status, headers: res.headers, body: ct.includes('json') ? await res.json() : Buffer.from(await res.arrayBuffer()) };
}
const put = (user, p, baseVersion, data) =>
  api(user, 'PUT', `/api/projects/demo/file?path=${encodeURIComponent(p)}&baseVersion=${baseVersion}`, Buffer.from(data));

test('accounts: sign-up needs the code, logins are checked, names come from the account', async () => {
  assert.equal((await api('alice', 'GET', '/api/projects', undefined, 'not-a-token')).status, 401);
  assert.equal((await api('x', 'GET', '/api/projects', undefined, null)).status, 401);
  assert.equal((await api('alice', 'GET', '/api/projects/nope/files')).status, 404);
  const post = (url, body) => fetch(base + url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) });
  assert.equal((await post('/auth/register', { email: 'e@x.com', password: 'longenough', name: 'eve', teamCode: 'guess' })).status, 403);
  assert.equal((await register('alice2', 'alice@example.com')).status, 409, 'duplicate email');
  assert.equal((await register('ALICE', 'other@example.com')).status, 409, 'duplicate name, any case');
  assert.equal((await register('dave', 'dave@example.com', 'short')).status, 400);
  assert.equal((await post('/auth/login', { email: 'alice@example.com', password: 'wrong password!' })).status, 401);
  const ok = await (await post('/auth/login', { email: 'ALICE@example.com', password: 'correct horse battery' })).json();
  assert.equal(ok.name, 'alice');
  assert.equal(ok.isAdmin, true, 'first account is the admin');
  assert.equal((await api('bob', 'GET', '/auth/users')).status, 403);
  // whoever the token belongs to is who they act as
  await api('bob', 'POST', '/api/projects', { id: 'whoami' });
  const up = await api('bob', 'PUT', '/api/projects/whoami/file?path=a.sldprt&baseVersion=0', Buffer.from('x'));
  assert.equal(up.body.author, 'bob');
});

test('too many wrong passwords get throttled', async () => {
  const post = () => fetch(base + '/auth/login', { method: 'POST', headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email: 'carol@example.com', password: 'wrong password!' }) });
  for (let i = 0; i < 8; i++) assert.equal((await post()).status, 401);
  assert.equal((await post()).status, 429);
  clock += 11 * 60_000;
  assert.equal((await post()).status, 401);
});

test('admin can remove a user: sessions die and locks free', async () => {
  await register('mallory');
  await api('mallory', 'POST', '/api/projects/whoami/lock', { path: 'a.sldprt' });
  assert.equal((await api('alice', 'GET', '/auth/users')).body.users.length >= 4, true);
  assert.equal((await api('alice', 'DELETE', '/auth/users?email=mallory@example.com')).status, 200);
  assert.equal((await api('mallory', 'GET', '/api/projects')).status, 401);
  assert.equal((await api('bob', 'POST', '/api/projects/whoami/lock', { path: 'a.sldprt' })).status, 200);
  assert.equal((await api('alice', 'DELETE', '/auth/users?email=alice@example.com')).status, 400, "can't remove yourself");
});

test('encrypted projects: salt/check are stored, content id decides "unchanged", server keeps only ciphertext', async () => {
  const mk = await api('alice', 'POST', '/api/projects', { id: 'secret', salt: 'c2FsdHNhbHRzYWx0cw==', check: 'Y2hlY2s=' });
  assert.equal(mk.status, 201);
  assert.deepEqual((await api('bob', 'GET', '/api/projects/secret/meta')).body, { id: 'secret', salt: 'c2FsdHNhbHRzYWx0cw==', check: 'Y2hlY2s=' });
  assert.equal((await api('bob', 'POST', '/api/projects', { id: 'bad', salt: '!!', check: 'x' })).status, 400);
  const cid = 'a'.repeat(64);
  const putS = (data, chash) => api('alice', 'PUT', `/api/projects/secret/file?path=p.sldprt&baseVersion=${chash === 'again' ? 1 : 0}&chash=${chash === 'again' ? cid : chash}`, Buffer.from(data));
  const one = await putS('ciphertext-1', cid);
  assert.equal(one.body.hash, cid, 'listing shows the content id, not the blob hash');
  const again = await putS('ciphertext-2-different-iv', 'again');
  assert.equal(again.body.unchanged, true, 'same content id = same plaintext, even though the bytes differ');
  assert.equal((await api('bob', 'GET', '/api/projects/secret/file?path=p.sldprt')).body.toString(), 'ciphertext-1');
});

test('upload, list, download, and unchanged re-upload keeps the version', async () => {
  const up = await put('alice', 'parts/Bracket.SLDPRT', 0, 'v1');
  assert.equal(up.status, 200);
  assert.equal(up.body.version, 1);
  const list = await api('bob', 'GET', '/api/projects/demo/files');
  assert.deepEqual(list.body.files.map((f) => [f.path, f.version, f.author]), [['parts/Bracket.SLDPRT', 1, 'alice']]);
  const dl = await api('bob', 'GET', '/api/projects/demo/file?path=parts/Bracket.SLDPRT');
  assert.equal(dl.body.toString(), 'v1');
  assert.equal(dl.headers.get('x-version'), '1');
  const same = await put('alice', 'parts/Bracket.SLDPRT', 1, 'v1');
  assert.equal(same.body.version, 1);
  assert.equal(same.body.unchanged, true);
});

test('stale baseVersion gets 409', async () => {
  await put('alice', 'stale.sldprt', 0, 'a');
  await put('alice', 'stale.sldprt', 1, 'b');
  const r = await put('bob', 'stale.sldprt', 1, 'c');
  assert.equal(r.status, 409);
  assert.equal(r.body.version, 2);
});

test('locks block other users until released', async () => {
  await put('alice', 'locked.sldprt', 0, 'a');
  assert.equal((await api('alice', 'POST', '/api/projects/demo/lock', { path: 'locked.sldprt', version: 1 })).status, 200);
  const blocked = await put('bob', 'locked.sldprt', 1, 'bob');
  assert.equal(blocked.status, 423);
  assert.equal(blocked.body.lockedBy, 'alice');
  assert.equal((await api('bob', 'POST', '/api/projects/demo/lock', { path: 'locked.sldprt' })).status, 423);
  assert.equal((await api('bob', 'DELETE', '/api/projects/demo/lock?path=locked.sldprt')).status, 423);
  const files = (await api('bob', 'GET', '/api/projects/demo/files')).body.files;
  assert.equal(files.find((f) => f.path === 'locked.sldprt').lockedBy, 'alice');
  assert.equal((await put('alice', 'locked.sldprt', 1, 'alice2')).status, 200);
  await api('alice', 'DELETE', '/api/projects/demo/lock?path=locked.sldprt');
  assert.equal((await put('bob', 'locked.sldprt', 2, 'bob')).status, 200);
  // a lock on a stale copy is refused
  assert.equal((await api('alice', 'POST', '/api/projects/demo/lock', { path: 'locked.sldprt', version: 2 })).status, 409);
});

test('locks expire without heartbeat; heartbeat extends them', async () => {
  await api('alice', 'POST', '/api/projects/demo/lock', { path: 'hb.sldprt' });
  clock += LOCK_MS - 1000;
  const hb = await api('alice', 'POST', '/api/projects/demo/heartbeat');
  assert.deepEqual(hb.body.locks, ['hb.sldprt']);
  clock += LOCK_MS - 1000; // still alive thanks to heartbeat
  assert.equal((await api('bob', 'POST', '/api/projects/demo/lock', { path: 'hb.sldprt' })).status, 423);
  clock += 2000; // now expired (alice's PC "crashed")
  sweep();
  assert.equal((await api('bob', 'POST', '/api/projects/demo/lock', { path: 'hb.sldprt' })).status, 200);
});

test('paths ignore case and slash direction; unsafe paths are rejected', async () => {
  assert.equal(normPath('a\\b.sldprt'), 'a/b.sldprt');
  for (const bad of ['../x', '/abs', 'C:/x', 'a//b', 'a/./b', '', 'a/b/', 'x:stream'])
    assert.equal(normPath(bad), null, bad);
  await put('alice', 'Sub/Case.SLDPRT', 0, 'one');
  const r = await put('bob', 'sub\\case.sldprt', 1, 'two');
  assert.equal(r.status, 200);
  assert.equal(r.body.path, 'Sub/Case.SLDPRT');
  assert.equal(r.body.version, 2);
  assert.equal((await put('alice', '../evil', 0, 'x')).status, 400);
});

test('restore makes an old version current again, unless someone else holds the lock', async () => {
  await put('alice', 'rb.sldprt', 0, 'good');
  await put('bob', 'rb.sldprt', 1, 'broke the mates');
  const r = await api('alice', 'POST', '/api/projects/demo/restore', { path: 'rb.sldprt', version: 1 });
  assert.equal(r.status, 200);
  assert.equal(r.body.version, 3);
  assert.equal(r.body.restoredFrom, 1);
  assert.equal((await api('carol', 'GET', '/api/projects/demo/file?path=rb.sldprt')).body.toString(), 'good');
  await api('bob', 'POST', '/api/projects/demo/lock', { path: 'rb.sldprt' });
  assert.equal((await api('alice', 'POST', '/api/projects/demo/restore', { path: 'rb.sldprt', version: 2 })).status, 423);
  assert.equal((await api('bob', 'POST', '/api/projects/demo/restore', { path: 'rb.sldprt', version: 99 })).status, 404);
});

test('who has a file open: reported by heartbeat, listed per file, expires', async () => {
  await put('alice', 'open.sldprt', 0, 'x');
  await api('bob', 'POST', '/api/projects/demo/heartbeat', { open: ['Open.SLDPRT', '../evil', 'other.sldprt'] });
  const f = (await api('alice', 'GET', '/api/projects/demo/files')).body.files.find((x) => x.path === 'open.sldprt');
  assert.deepEqual(f.openBy, ['bob'], 'case-insensitive match, bad paths ignored');
  await api('bob', 'POST', '/api/projects/demo/heartbeat', { open: [] });
  assert.deepEqual((await api('alice', 'GET', '/api/projects/demo/files')).body.files.find((x) => x.path === 'open.sldprt').openBy, []);
  await api('bob', 'POST', '/api/projects/demo/heartbeat', { open: ['open.sldprt'] });
  clock += LOCK_MS + 1000;
  assert.deepEqual((await api('alice', 'GET', '/api/projects/demo/files')).body.files.find((x) => x.path === 'open.sldprt').openBy, [], 'stale after a crash');
});

test('change details (meta): only the author can set them; history returns them', async () => {
  await put('alice', 'meta.sldprt', 0, 'x');
  const post = (user, body) => fetch(`${base}/api/projects/demo/meta?path=meta.sldprt&version=1`, { method: 'POST',
    headers: { Authorization: `Bearer ${tokens[user]}`, 'Content-Type': 'text/plain' }, body }).then((r) => r.json());
  assert.equal((await post('bob', 'QUJD')).ok, false, 'not the author');
  assert.equal((await post('alice', 'not base64!!')).error, 'meta must be base64');
  assert.equal((await post('alice', 'QUJD')).ok, true);
  assert.equal((await api('bob', 'GET', '/api/projects/demo/history?path=meta.sldprt')).body.versions[0].meta, 'QUJD');
});

test('ask to release: holder is nudged once, waiter is told when it frees', async () => {
  const connect = (name) => new Promise((resolve) => {
    const ws = new WS(`${base.replace('http', 'ws')}/ws?project=demo`, { headers: { Authorization: `Bearer ${tokens[name]}` } });
    const msgs = [];
    ws.on('message', (d) => msgs.push(JSON.parse(d.toString())));
    ws.on('open', () => resolve({ ws, msgs }));
  });
  const until = async (fn) => { for (let i = 0; i < 100 && !fn(); i++) await new Promise((r) => setTimeout(r, 20)); return fn(); };
  await put('alice', 'nudge.sldprt', 0, 'x');
  assert.equal((await api('bob', 'POST', '/api/projects/demo/nudge', { path: 'nudge.sldprt' })).status, 409, 'nobody has it');
  await api('alice', 'POST', '/api/projects/demo/lock', { path: 'nudge.sldprt' });
  assert.equal((await api('alice', 'POST', '/api/projects/demo/nudge', { path: 'nudge.sldprt' })).status, 400, 'own lock');
  const a = await connect('alice'), b = await connect('bob');
  assert.equal((await api('bob', 'POST', '/api/projects/demo/nudge', { path: 'nudge.sldprt' })).body.holder, 'alice');
  assert.equal(await until(() => a.msgs.some((m) => m.type === 'nudge' && m.from === 'bob')), true);
  await api('bob', 'POST', '/api/projects/demo/nudge', { path: 'nudge.sldprt' });
  await new Promise((r) => setTimeout(r, 100));
  assert.equal(a.msgs.filter((m) => m.type === 'nudge').length, 1, 'repeat within a minute is not re-sent');
  await api('alice', 'DELETE', '/api/projects/demo/lock?path=nudge.sldprt');
  assert.equal(await until(() => b.msgs.some((m) => m.type === 'lock.free' && m.to.includes('bob'))), true);
  a.ws.close(); b.ws.close();
});

test('websocket gets hello, presence, file.updated and lock.changed; history lists versions', async () => {
  const wsUrl = `${base.replace('http', 'ws')}/ws?project=demo`;
  const ws = new WS(wsUrl, { headers: { Authorization: `Bearer ${tokens.carol}` } });
  const msgs = [];
  const waitFor = (type) => new Promise((resolve) => {
    const check = () => { const m = msgs.find((x) => x.type === type); if (m) resolve(m); else setTimeout(check, 10); };
    check();
  });
  ws.on('message', (d) => msgs.push(JSON.parse(d.toString())));
  assert.equal((await waitFor('hello')).online.includes('carol'), true);
  await put('alice', 'ws.sldprt', 0, 'hi');
  assert.equal((await waitFor('file.updated')).path, 'ws.sldprt');
  await api('alice', 'POST', '/api/projects/demo/lock', { path: 'ws.sldprt' });
  assert.equal((await waitFor('lock.changed')).user, 'alice');
  ws.close();
  const bad = new WS(wsUrl, { headers: { Authorization: 'Bearer nope' } });
  const refused = await new Promise((r) => { bad.on('unexpected-response', (q, res) => r(res.statusCode)); bad.on('error', () => {}); });
  assert.equal(refused, 401);
  const h = await api('bob', 'GET', '/api/projects/demo/history?path=Sub/Case.SLDPRT');
  assert.deepEqual(h.body.versions.map((v) => v.version), [2, 1]);
});
