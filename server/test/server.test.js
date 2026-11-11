import { test, before, after } from 'node:test';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createApp, normPath, LOCK_MS } from '../src/app.js';

const KEY = 'test-key';
let clock = 1_800_000_000_000;
let base, server, sweep, dataDir;

before(async () => {
  dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'solidsync-'));
  ({ server, sweep } = createApp({ teamKey: KEY, dataDir, now: () => clock }));
  await new Promise((r) => server.listen(0, r));
  base = `http://127.0.0.1:${server.address().port}`;
  await api('alice', 'POST', '/api/projects', { id: 'demo' });
});
after(async () => {
  const closed = new Promise((r) => server.close(r)); // 'close' also closes the db, which Windows needs before rm
  server.closeAllConnections();
  await closed;
  fs.rmSync(dataDir, { recursive: true, force: true });
});

async function api(user, method, url, body, key = KEY) {
  const raw = Buffer.isBuffer(body);
  const res = await fetch(base + url, {
    method,
    headers: { 'X-Team-Key': key, 'X-User': user, ...(body && !raw ? { 'Content-Type': 'application/json' } : {}) },
    body: body === undefined ? undefined : raw ? body : JSON.stringify(body),
  });
  const ct = res.headers.get('content-type') || '';
  return { status: res.status, headers: res.headers, body: ct.includes('json') ? await res.json() : Buffer.from(await res.arrayBuffer()) };
}
const put = (user, p, baseVersion, data) =>
  api(user, 'PUT', `/api/projects/demo/file?path=${encodeURIComponent(p)}&baseVersion=${baseVersion}`, Buffer.from(data));

test('rejects a bad team key and a missing user', async () => {
  assert.equal((await api('alice', 'GET', '/api/projects', undefined, 'wrong')).status, 401);
  assert.equal((await api('', 'GET', '/api/projects')).status, 400);
  assert.equal((await api('alice', 'GET', '/api/projects/nope/files')).status, 404);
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

test('websocket gets hello, presence, file.updated and lock.changed; history lists versions', async () => {
  const ws = new WebSocket(`${base.replace('http', 'ws')}/ws?key=${KEY}&user=carol&project=demo`);
  const msgs = [];
  const waitFor = (type) => new Promise((resolve) => {
    const check = () => { const m = msgs.find((x) => x.type === type); if (m) resolve(m); else setTimeout(check, 10); };
    check();
  });
  ws.onmessage = (e) => msgs.push(JSON.parse(e.data));
  assert.equal((await waitFor('hello')).online.includes('carol'), true);
  await put('alice', 'ws.sldprt', 0, 'hi');
  assert.equal((await waitFor('file.updated')).path, 'ws.sldprt');
  await api('alice', 'POST', '/api/projects/demo/lock', { path: 'ws.sldprt' });
  assert.equal((await waitFor('lock.changed')).user, 'alice');
  ws.close();
  const bad = new WebSocket(`${base.replace('http', 'ws')}/ws?key=nope&user=carol&project=demo`);
  await new Promise((r) => { bad.onerror = r; bad.onclose = r; });
  const h = await api('bob', 'GET', '/api/projects/demo/history?path=Sub/Case.SLDPRT');
  assert.deepEqual(h.body.versions.map((v) => v.version), [2, 1]);
});
