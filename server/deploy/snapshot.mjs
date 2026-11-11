// Writes a consistent copy of the live database to the path given as the first argument (safe while the server is running).
// Run by deploy/entrypoint.sh before each backup upload. Reads solidsync.db under SOLIDSYNC_DATA; writes only the copy.
import { DatabaseSync } from 'node:sqlite';
import path from 'node:path';
const out = process.argv[2];
if (!out) { console.error('usage: node snapshot.mjs <output.db>'); process.exit(1); }
const db = new DatabaseSync(path.join(process.env.SOLIDSYNC_DATA || 'data', 'solidsync.db'));
db.exec(`VACUUM INTO '${out.replace(/'/g, "''")}'`);
db.close();
