import { fileURLToPath } from 'node:url';
import { createApp } from './app.js';

const teamKey = process.env.SOLIDSYNC_TEAM_KEY;
if (!teamKey) {
  console.error('Set SOLIDSYNC_TEAM_KEY first (the shared secret every teammate enters in the add-in).');
  process.exit(1);
}
const port = Number(process.env.PORT || 8080);
const dataDir = process.env.SOLIDSYNC_DATA || fileURLToPath(new URL('../data', import.meta.url));

const { server } = createApp({ teamKey, dataDir });
server.listen(port, () => console.log(`SolidSync server on http://localhost:${port} (data: ${dataDir})`));
