// Content-addressed blob store on local disk. Swap for S3 later: same put/pathOf shape.
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import path from 'node:path';

export function blobStore(dir) {
  fs.mkdirSync(dir, { recursive: true });
  const pathOf = (hash) => path.join(dir, hash.slice(0, 2), hash);
  return {
    pathOf,
    put(buf) {
      const hash = createHash('sha256').update(buf).digest('hex');
      const file = pathOf(hash);
      if (!fs.existsSync(file)) {
        fs.mkdirSync(path.dirname(file), { recursive: true });
        const tmp = `${file}.${process.pid}.${Date.now()}.tmp`;
        fs.writeFileSync(tmp, buf);
        fs.renameSync(tmp, file); // atomic, so a crash never leaves a half-written blob
      }
      return hash;
    },
  };
}
