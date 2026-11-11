// Browser (and Node) version of the add-in's Vault.cs: opens a project with its password and decrypts files.
// Format: "SSE1" | IV(16) | AES-256-CBC ciphertext | HMAC-SHA256 over everything before it. Key = PBKDF2-SHA256, 200k rounds.
const subtle = globalThis.crypto.subtle;
const CHECK = 'solidsync-project-check';

export const fromB64 = (s) => Uint8Array.from(atob(s), (c) => c.charCodeAt(0));

export async function openVault(password, saltB64, checkB64) {
  const base = await subtle.importKey('raw', new TextEncoder().encode(password), 'PBKDF2', false, ['deriveBits']);
  // .NET's Rfc2898DeriveBytes.GetBytes(32) x3 = the first 96 bytes of one PBKDF2 stream
  const bits = new Uint8Array(await subtle.deriveBits({ name: 'PBKDF2', hash: 'SHA-256', salt: fromB64(saltB64), iterations: 200000 }, base, 96 * 8));
  const encKey = await subtle.importKey('raw', bits.slice(0, 32), 'AES-CBC', false, ['decrypt']);
  const macKey = await subtle.importKey('raw', bits.slice(32, 64), { name: 'HMAC', hash: 'SHA-256' }, false, ['verify']);
  const vault = {
    async decrypt(blob) {
      blob = new Uint8Array(blob);
      if (blob.length < 4 + 16 + 16 + 32 || new TextDecoder().decode(blob.slice(0, 4)) !== 'SSE1') throw new Error('not an encrypted SolidSync file');
      const body = blob.slice(0, blob.length - 32);
      if (!(await subtle.verify('HMAC', macKey, blob.slice(blob.length - 32), body))) throw new Error('wrong password or damaged file');
      return new Uint8Array(await subtle.decrypt({ name: 'AES-CBC', iv: blob.slice(4, 20) }, encKey, body.slice(20)));
    },
  };
  let ok = false;
  try { ok = new TextDecoder().decode(await vault.decrypt(fromB64(checkB64))) === CHECK; } catch { /* wrong password */ }
  if (!ok) throw new Error('Wrong project password');
  return vault;
}

// STL (binary or ASCII) -> Float32Array of triangle vertex positions (x,y,z per vertex).
export function parseStl(bytes) {
  const dv = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  if (bytes.length >= 84) {
    const n = dv.getUint32(80, true);
    if (84 + n * 50 === bytes.length) {
      const out = new Float32Array(n * 9);
      for (let i = 0; i < n; i++) for (let k = 0; k < 9; k++) out[i * 9 + k] = dv.getFloat32(84 + i * 50 + 12 + k * 4, true);
      return out;
    }
  }
  const nums = [...new TextDecoder().decode(bytes).matchAll(/vertex\s+(\S+)\s+(\S+)\s+(\S+)/g)].flatMap((m) => [+m[1], +m[2], +m[3]]);
  return Float32Array.from(nums);
}
