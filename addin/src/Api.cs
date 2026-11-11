using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;

namespace SolidSync
{
    public class ApiException : Exception
    {
        public readonly int Status;
        public readonly Dictionary<string, object> Body;
        public ApiException(int status, Dictionary<string, object> body, string msg) : base(msg) { Status = status; Body = body; }
        public string LockedBy { get { return Body != null && Body.ContainsKey("lockedBy") ? Body["lockedBy"] as string : null; } }
    }

    // Blocking HTTP client for the SolidSync server. Call from a background thread except for quick lock calls.
    public class Api
    {
        readonly Config cfg;
        public Api(Config cfg) { this.cfg = cfg; }

        string Root { get { return cfg.ServerUrl.TrimEnd('/') + "/api/projects"; } }
        string Proj(string rel) { return Root + "/" + Uri.EscapeDataString(cfg.ProjectId) + rel; }
        static string Q(string path) { return Uri.EscapeDataString(path.Replace('\\', '/')); }

        HttpWebRequest Req(string method, string url)
        {
            var r = (HttpWebRequest)WebRequest.Create(url);
            r.Method = method;
            r.Headers["Authorization"] = "Bearer " + cfg.Token;
            r.Timeout = 30000;
            r.ReadWriteTimeout = 300000;
            return r;
        }

        static HttpWebResponse Send(HttpWebRequest r, byte[] body, string contentType)
        {
            try
            {
                if (body != null)
                {
                    r.ContentType = contentType;
                    r.ContentLength = body.Length;
                    using (var s = r.GetRequestStream()) s.Write(body, 0, body.Length);
                }
                return (HttpWebResponse)r.GetResponse();
            }
            catch (WebException e)
            {
                var resp = e.Response as HttpWebResponse;
                if (resp == null) throw;
                Dictionary<string, object> err = null;
                try { using (var sr = new StreamReader(resp.GetResponseStream())) err = Util.Json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd()); }
                catch { }
                var msg = err != null && err.ContainsKey("error") ? (string)err["error"] : resp.StatusDescription;
                throw new ApiException((int)resp.StatusCode, err, msg);
            }
        }

        static Dictionary<string, object> SendJson(HttpWebRequest r, object body)
        {
            var bytes = body == null ? null : Encoding.UTF8.GetBytes(Util.Json.Serialize(body));
            using (var resp = Send(r, bytes, "application/json"))
            using (var sr = new StreamReader(resp.GetResponseStream()))
                return Util.Json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
        }

        // Sign in (register = false) or create an account (register = true). No session needed yet. Returns token, email, name.
        public static Dictionary<string, object> Auth(string serverUrl, bool register, string email, string password, string name, string teamCode)
        {
            var r = (HttpWebRequest)WebRequest.Create(serverUrl.TrimEnd('/') + "/auth/" + (register ? "register" : "login"));
            r.Method = "POST";
            r.Timeout = 30000;
            var body = new Dictionary<string, object> { { "email", email }, { "password", password } };
            if (register) { body["name"] = name; body["teamCode"] = teamCode; }
            return SendJson(r, body);
        }

        public Dictionary<string, object> CreateProject(string id, string salt, string check)
        {
            return SendJson(Req("POST", Root), new Dictionary<string, object> { { "id", id }, { "salt", salt }, { "check", check } });
        }

        // Encryption parameters of the project: salt and check are null for an unencrypted (older) project.
        public Dictionary<string, object> ProjectMeta() { return SendJson(Req("GET", Proj("/meta")), null); }

        public Dictionary<string, object> ListFiles() { return SendJson(Req("GET", Proj("/files")), null); }

        public void Download(string path, string toFile)
        {
            using (var resp = Send(Req("GET", Proj("/file?path=" + Q(path))), null, null))
            using (var src = resp.GetResponseStream())
            using (var dst = File.Create(toFile))
                src.CopyTo(dst);
        }

        public Dictionary<string, object> Upload(string path, byte[] data, int baseVersion, string contentId)
        {
            var r = Req("PUT", Proj("/file?path=" + Q(path) + "&baseVersion=" + baseVersion + (contentId != null ? "&chash=" + contentId : "")));
            using (var resp = Send(r, data, "application/octet-stream"))
            using (var sr = new StreamReader(resp.GetResponseStream()))
                return Util.Json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
        }

        public Dictionary<string, object> Lock(string path, int version)
        {
            var body = new Dictionary<string, object> { { "path", path.Replace('\\', '/') } };
            if (version > 0) body["version"] = version;
            var r = Req("POST", Proj("/lock"));
            r.Timeout = 5000; // called on the SOLIDWORKS UI thread
            return SendJson(r, body);
        }

        public Dictionary<string, object> History(string path) { return SendJson(Req("GET", Proj("/history?path=" + Q(path))), null); }

        public Dictionary<string, object> Restore(string path, int version)
        {
            var r = Req("POST", Proj("/restore"));
            r.Timeout = 10000; // called on the SOLIDWORKS UI thread
            return SendJson(r, new Dictionary<string, object> { { "path", path.Replace('\\', '/') }, { "version", version } });
        }

        public void Unlock(string path) { SendJson(Req("DELETE", Proj("/lock?path=" + Q(path))), null); }

        // Keeps locks and presence alive, and tells the server which project files are open in SOLIDWORKS right now.
        public Dictionary<string, object> Heartbeat(List<string> open)
        {
            return SendJson(Req("POST", Proj("/heartbeat")), new Dictionary<string, object> { { "open", open ?? new List<string>() } });
        }

        // Change details for a version, as base64 (already encrypted in encrypted projects).
        public void SetMeta(string path, int version, string base64)
        {
            var r = Req("POST", Proj("/meta?path=" + Q(path) + "&version=" + version));
            using (var resp = Send(r, Encoding.ASCII.GetBytes(base64), "text/plain")) { }
        }

        public Dictionary<string, object> Nudge(string path)
        {
            return SendJson(Req("POST", Proj("/nudge")), new Dictionary<string, object> { { "path", path.Replace('\\', '/') } });
        }
    }
}
