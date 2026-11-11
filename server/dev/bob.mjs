// Dev helper: act as a second teammate against a local server.
//   node dev/bob.mjs seed                  create project "demo" matching test-project (Axle v3, Plate v1)
//   node dev/bob.mjs lock <path>           take the lock
//   node dev/bob.mjs put <path> <file>     upload <file> as the next version (needs the lock or no lock)
//   node dev/bob.mjs putversion <path> <n> re-upload old version n as the next version (a "rollback" edit)
//   node dev/bob.mjs unlock <path>
//   node dev/bob.mjs ls
import fs from 'node:fs';

const BASE = process.env.SOLIDSYNC_URL || 'http://localhost:8090';
const CODE = process.env.SOLIDSYNC_TEAM_KEY || fs.readFileSync(new URL('../teamkey.txt', import.meta.url), 'utf8').trim(); // sign-up code
const tokens = {};
// Dev accounts: <name>@dev.test, created on first use. Works on unencrypted projects only (this script doesn't encrypt).
async function token(user) {
  if (tokens[user]) return tokens[user];
  const email = `${user.toLowerCase()}@dev.test`, password = 'dev-account-pass-1';
  const post = (p, b) => fetch(BASE + p, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(b) });
  let r = await post('/auth/login', { email, password });
  if (r.status !== 200) r = await post('/auth/register', { email, password, name: user, teamCode: CODE });
  const j = await r.json();
  if (!j.token) throw new Error(`can't sign in as ${user}: ${j.error}`);
  return (tokens[user] = j.token);
}
const USER = process.env.SOLIDSYNC_USER || 'Bob';
const P = `${BASE}/api/projects/demo`;
const TEST = new URL('../../test-project/', import.meta.url);

async function call(method, url, body, user = USER) {
  const raw = Buffer.isBuffer(body);
  const res = await fetch(url, { method, body: raw ? body : body && JSON.stringify(body),
    headers: { Authorization: `Bearer ${await token(user)}`, 'Content-Type': raw ? 'application/octet-stream' : 'application/json' } });
  const ct = res.headers.get('content-type') || '';
  const out = ct.includes('json') ? await res.json() : Buffer.from(await res.arrayBuffer());
  if (!res.ok) throw new Error(`${method} ${url} -> ${res.status} ${JSON.stringify(out)}`);
  return out;
}
const files = async () => (await call('GET', `${P}/files`)).files;
const current = async (p) => (await files()).find((f) => f.path.toLowerCase() === p.toLowerCase());
const put = async (p, buf, user) => {
  const cur = await current(p);
  return call('PUT', `${P}/file?path=${encodeURIComponent(p)}&baseVersion=${cur ? cur.version : 0}`, buf, user);
};

const [cmd, a, b] = process.argv.slice(2);
if (cmd === 'seed') {
  await call('POST', `${BASE}/api/projects`, { id: 'demo' }, 'Alice').catch((e) => console.log(e.message));
  // Alice's SOLIDWORKS already records Axle v3 / Plate v1, so rebuild that history.
  await put('Axle.SLDPRT', Buffer.from('placeholder v1'), 'Alice');
  await put('Axle.SLDPRT', Buffer.from('placeholder v2'), 'Bob');
  await put('Axle.SLDPRT', fs.readFileSync(new URL('Axle.SLDPRT', TEST)), 'Alice');
  await put('Plate.SLDPRT', fs.readFileSync(new URL('Plate.SLDPRT', TEST)), 'Bob');
} else if (cmd === 'lock') {
  console.log(await call('POST', `${P}/lock`, { path: a }));
} else if (cmd === 'unlock') {
  console.log(await call('DELETE', `${P}/lock?path=${encodeURIComponent(a)}`));
} else if (cmd === 'put') {
  console.log(await put(a, fs.readFileSync(b)));
} else if (cmd === 'putversion') {
  const old = await call('GET', `${P}/file?path=${encodeURIComponent(a)}&version=${b}`);
  console.log(await put(a, old));
} else if (cmd !== 'ls') {
  console.log('usage: seed | lock <path> | unlock <path> | put <path> <file> | putversion <path> <n> | ls');
}
console.table((await files()).map(({ path, version, author, lockedBy }) => ({ path, version, author, lockedBy })));
