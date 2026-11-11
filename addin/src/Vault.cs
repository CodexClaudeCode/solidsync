using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace SolidSync
{
    public class VaultException : Exception
    {
        public VaultException(string msg) : base(msg) { }
    }

    // End-to-end encryption for one project. The key comes from the project password and a public per-project salt,
    // so only people who know the password can read the files; the server only ever sees ciphertext.
    //   file = "SSE1" | IV (16) | AES-256-CBC ciphertext | HMAC-SHA256 over everything before it (encrypt-then-MAC)
    // .NET Framework 4.8 has no AES-GCM, so this is the standard CBC + HMAC construction.
    public class Vault
    {
        const int Iterations = 200000;
        static readonly byte[] Magic = Encoding.ASCII.GetBytes("SSE1");
        const string CheckText = "solidsync-project-check";
        readonly byte[] encKey = new byte[32], macKey = new byte[32], idKey = new byte[32];

        Vault(string password, byte[] salt)
        {
            using (var kdf = new Rfc2898DeriveBytes(Encoding.UTF8.GetBytes(password), salt, Iterations, HashAlgorithmName.SHA256))
            {
                Array.Copy(kdf.GetBytes(32), encKey, 32);
                Array.Copy(kdf.GetBytes(32), macKey, 32);
                Array.Copy(kdf.GetBytes(32), idKey, 32);
            }
        }

        // New project: returns the vault plus the public salt/check to store on the server.
        public static Vault CreateNew(string password, out string saltB64, out string checkB64)
        {
            var salt = new byte[16];
            using (var rng = new RNGCryptoServiceProvider()) rng.GetBytes(salt);
            var v = new Vault(password, salt);
            saltB64 = Convert.ToBase64String(salt);
            checkB64 = Convert.ToBase64String(v.Encrypt(Encoding.UTF8.GetBytes(CheckText)));
            return v;
        }

        // Existing project: throws VaultException if the password is wrong.
        public static Vault Open(string password, string saltB64, string checkB64)
        {
            var v = new Vault(password, Convert.FromBase64String(saltB64));
            try
            {
                if (Encoding.UTF8.GetString(v.Decrypt(Convert.FromBase64String(checkB64))) != CheckText) throw new VaultException("Wrong project password");
            }
            catch (CryptographicException) { throw new VaultException("Wrong project password"); }
            return v;
        }

        // Keyed content id: equal plaintext gives an equal id, but the server can't compute or reverse it.
        public string Id(byte[] plain)
        {
            using (var h = new HMACSHA256(idKey)) return Hex(h.ComputeHash(plain));
        }

        public byte[] Encrypt(byte[] plain)
        {
            using (var aes = Aes.Create())
            {
                aes.KeySize = 256; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7; aes.Key = encKey;
                aes.GenerateIV();
                byte[] ct;
                using (var enc = aes.CreateEncryptor()) ct = enc.TransformFinalBlock(plain, 0, plain.Length);
                var body = new byte[Magic.Length + 16 + ct.Length];
                Buffer.BlockCopy(Magic, 0, body, 0, Magic.Length);
                Buffer.BlockCopy(aes.IV, 0, body, Magic.Length, 16);
                Buffer.BlockCopy(ct, 0, body, Magic.Length + 16, ct.Length);
                byte[] mac;
                using (var h = new HMACSHA256(macKey)) mac = h.ComputeHash(body);
                var all = new byte[body.Length + 32];
                Buffer.BlockCopy(body, 0, all, 0, body.Length);
                Buffer.BlockCopy(mac, 0, all, body.Length, 32);
                return all;
            }
        }

        public byte[] Decrypt(byte[] blob)
        {
            if (blob.Length < Magic.Length + 16 + 16 + 32) throw new CryptographicException("not an encrypted SolidSync file");
            for (var i = 0; i < Magic.Length; i++)
                if (blob[i] != Magic[i]) throw new CryptographicException("not an encrypted SolidSync file");
            var bodyLen = blob.Length - 32;
            byte[] mac;
            using (var h = new HMACSHA256(macKey)) mac = h.ComputeHash(blob, 0, bodyLen);
            var diff = 0;
            for (var i = 0; i < 32; i++) diff |= mac[i] ^ blob[bodyLen + i]; // constant-time compare
            if (diff != 0) throw new CryptographicException("wrong password or damaged file");
            using (var aes = Aes.Create())
            {
                aes.KeySize = 256; aes.Mode = CipherMode.CBC; aes.Padding = PaddingMode.PKCS7; aes.Key = encKey;
                var iv = new byte[16];
                Buffer.BlockCopy(blob, Magic.Length, iv, 0, 16);
                aes.IV = iv;
                using (var dec = aes.CreateDecryptor()) return dec.TransformFinalBlock(blob, Magic.Length + 16, bodyLen - Magic.Length - 16);
            }
        }

        static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
    }
}
