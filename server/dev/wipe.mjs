// Deletes every project, file version, lock and stored blob. Accounts and sessions are kept. Stop the server first.
// Called by hand: node server\dev\wipe.mjs. No other file does this. Tables: projects, versions, locks (cleared); users, sessions (kept).
// User's instruction: "can you wipe everything all the testing is down clear all the solidowork files so everyone has nothing" (server only).
import { DatabaseSync } from 'node:sqlite';
import fs from 'node:fs';
const dir = new URL('../data/', import.meta.url);
const db = new DatabaseSync(new URL('solidsync.db', dir));
for (const t of ['versions', 'locks', 'projects', 'drafts', 'milestones', 'comments', 'previews'])
  try { db.exec('DELETE FROM ' + t); } catch { /* table from a newer version not created yet */ }
db.exec('PRAGMA wal_checkpoint(TRUNCATE)');
const users = db.prepare('SELECT COUNT(*) n FROM users').get().n;
db.close();
fs.rmSync(new URL('blobs/', dir), { recursive: true, force: true });
fs.mkdirSync(new URL('blobs/', dir));
console.log('wiped projects, versions, locks, blobs. accounts kept: ' + users);
