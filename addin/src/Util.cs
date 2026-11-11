using System;
using System.IO;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace SolidSync
{
    static class Util
    {
        public static readonly string AppDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SolidSync");
        static readonly object logGate = new object();

        // shortcut: log grows forever; add rotation if anyone runs this for months
        public static void Log(string msg)
        {
            try
            {
                lock (logGate)
                {
                    Directory.CreateDirectory(AppDir);
                    File.AppendAllText(Path.Combine(AppDir, "log.txt"),
                        DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + msg + Environment.NewLine);
                }
            }
            catch { }
        }

        public static JavaScriptSerializer Json
        {
            get { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        }

        public static string Sha256(byte[] data)
        {
            using (var h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(data)).Replace("-", "").ToLowerInvariant();
        }

        // SOLIDWORKS may hold the file open, so always read with full sharing.
        public static byte[] ReadShared(string path)
        {
            using (var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                var buf = new byte[s.Length];
                int off = 0, n;
                while (off < buf.Length && (n = s.Read(buf, off, buf.Length - off)) > 0) off += n;
                return buf;
            }
        }
    }
}
