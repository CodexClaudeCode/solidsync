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

        static HttpWebResponse Send(HttpWebRequest r, byte[] body, string contentType, Action<long, long> progress = null)
        {
            try
            {
                if (body != null)
                {
                    r.ContentType = contentType;
                    r.ContentLength = body.Length;
                    if (progress != null) r.AllowWriteStreamBuffering = false; // so progress reflects bytes actually sent
                    using (var s = r.GetRequestStream())
                        for (var at = 0; at < body.Length; at += 65536)
                        {
                            s.Write(body, at, Math.Min(65536, body.Length - at));
                            if (progress != null) progress(Math.Min(at + 65536, body.Length), body.Length);
                        }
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

        public List<string> ListProjects()
        {
            var r = SendJson(Req("GET", Root), null);
            var ids = new List<string>();
            foreach (var p in (System.Collections.IEnumerable)r["projects"]) ids.Add((string)((Dictionary<string, object>)p)["id"]);
            return ids;
        }

        public Dictionary<string, object> CreateProject(string id, string salt, string check)
        {
            return SendJson(Req("POST", Root), new Dictionary<string, object> { { "id", id }, { "salt", salt }, { "check", check } });
        }

        // Encryption parameters of the project: salt and check are null for an unencrypted (older) project.
        public Dictionary<string, object> ProjectMeta() { return SendJson(Req("GET", Proj("/meta")), null); }

        public Dictionary<string, object> ListFiles() { return SendJson(Req("GET", Proj("/files")), null); }

        // version 0 = current. progress(bytes so far, total or -1).
        public void Download(string path, string toFile, int version = 0, Action<long, long> progress = null)
        {
            Fetch(Proj("/file?path=" + Q(path) + (version > 0 ? "&version=" + version : "")), toFile, progress);
        }

        void Fetch(string url, string toFile, Action<long, long> progress)
        {
            using (var resp = Send(Req("GET", url), null, null))
            using (var src = resp.GetResponseStream())
            using (var dst = File.Create(toFile))
            {
                var buf = new byte[65536];
                long done = 0;
                int n;
                while ((n = src.Read(buf, 0, buf.Length)) > 0)
                {
                    dst.Write(buf, 0, n);
                    done += n;
                    if (progress != null) progress(done, resp.ContentLength);
                }
            }
        }

        public Dictionary<string, object> Upload(string path, byte[] data, int baseVersion, string contentId, Action<long, long> progress = null)
        {
            var r = Req("PUT", Proj("/file?path=" + Q(path) + "&baseVersion=" + baseVersion + (contentId != null ? "&chash=" + contentId : "")));
            return Read(Send(r, data, "application/octet-stream", progress));
        }

        static Dictionary<string, object> Read(HttpWebResponse resp)
        {
            using (resp)
            using (var sr = new StreamReader(resp.GetResponseStream()))
                return Util.Json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
        }

        // A draft save: kept on the server, visible only to you, until published.
        public Dictionary<string, object> UploadDraft(string path, byte[] data, Action<long, long> progress = null)
        {
            return Read(Send(Req("PUT", Proj("/draft?path=" + Q(path))), data, "application/octet-stream", progress));
        }

        public void UploadPreview(string path, int version, byte[] data)
        {
            Read(Send(Req("PUT", Proj("/preview?path=" + Q(path) + "&version=" + version)), data, "application/octet-stream"));
        }

        public void SetNote(string path, int version, string base64)
        {
            Read(Send(Req("POST", Proj("/note?path=" + Q(path) + "&version=" + version)), Encoding.ASCII.GetBytes(base64), "text/plain"));
        }

        public Dictionary<string, object> Delete(string path)
        {
            return SendJson(Req("POST", Proj("/delete")), new Dictionary<string, object> { { "path", path.Replace('\\', '/') } });
        }

        public Dictionary<string, object> Rename(string path, string to)
        {
            return SendJson(Req("POST", Proj("/rename")), new Dictionary<string, object> { { "path", path.Replace('\\', '/') }, { "to", to.Replace('\\', '/') } });
        }

        public Dictionary<string, object> Milestones() { return SendJson(Req("GET", Proj("/milestones")), null); }
        public Dictionary<string, object> CreateMilestone(string name)
        {
            return SendJson(Req("POST", Proj("/milestones")), new Dictionary<string, object> { { "name", name } });
        }

        public Dictionary<string, object> Comments(string path) { return SendJson(Req("GET", Proj("/comments?path=" + Q(path))), null); }
        public void AddComment(string path, string base64, List<string> to)
        {
            SendJson(Req("POST", Proj("/comments")), new Dictionary<string, object> { { "path", path.Replace('\\', '/') }, { "body", base64 }, { "to", to } });
        }

        // ---- account / admin
        string AuthUrl(string rel) { return cfg.ServerUrl.TrimEnd('/') + "/auth" + rel; }
        public Dictionary<string, object> Me() { return SendJson(Req("GET", AuthUrl("/me")), null); }
        public Dictionary<string, object> Users() { return SendJson(Req("GET", AuthUrl("/users")), null); }
        public void RemoveUser(string email) { SendJson(Req("DELETE", AuthUrl("/users?email=" + Uri.EscapeDataString(email))), null); }
        public string InviteCode() { return (string)SendJson(Req("GET", AuthUrl("/invite")), null)["code"]; }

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
