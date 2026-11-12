using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace SolidSync
{
    // Saved to %APPDATA%\SolidSync\config.json. Passwords are never stored: the sign-in session token and the
    // project password are encrypted with Windows DPAPI (readable only by this Windows user on this PC).
    // What this PC remembers about a project, so switching back later needs no questions (password stays DPAPI-encrypted).
    public class SavedProject { public string Id = "", Folder = "", PasswordProtected = ""; }

    public class Config
    {
        public System.Collections.Generic.List<SavedProject> Saved = new System.Collections.Generic.List<SavedProject>();
        public string ServerUrl = "http://localhost:8080";
        public string Email = "";
        public string UserName = "";           // the account's display name (set by the server at sign-in)
        public string ProjectId = "";
        public string LocalFolder = "";
        public string TokenProtected = "";
        public string ProjectPasswordProtected = "";
        public int AutoSaveSeconds = 10; // save project files this long after they become unsaved; 0 = off
        public int AutoReleaseMinutes = 10; // release a lock once its file hasn't been open in SOLIDWORKS this long; 0 = never
        public bool ExportPreviews = true;  // export a 3D preview (STL) on save for the web viewer

        static string Protect(string s)
        {
            return string.IsNullOrEmpty(s) ? "" :
                Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), null, DataProtectionScope.CurrentUser));
        }
        static string Unprotect(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), null, DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }

        [ScriptIgnore]
        public string Token { get { return Unprotect(TokenProtected); } set { TokenProtected = Protect(value); } }
        [ScriptIgnore]
        public string ProjectPassword { get { return Unprotect(ProjectPasswordProtected); } set { ProjectPasswordProtected = Protect(value); } }

        public SavedProject FindSaved(string id) { return Saved.Find(p => p.Id == id); }

        // Store the current project's folder and password under its id.
        public void Remember()
        {
            if (string.IsNullOrEmpty(ProjectId)) return;
            var s = FindSaved(ProjectId);
            if (s == null) Saved.Add(s = new SavedProject { Id = ProjectId });
            s.Folder = LocalFolder; s.PasswordProtected = ProjectPasswordProtected;
        }

        static string FilePath { get { return Path.Combine(Util.AppDir, "config.json"); } }

        public static Config Load()
        {
            try
            {
                if (File.Exists(FilePath)) return Util.Json.Deserialize<Config>(File.ReadAllText(FilePath));
            }
            catch (Exception e) { Util.Log("config load failed: " + e.Message); }
            return new Config();
        }

        public void Save()
        {
            Directory.CreateDirectory(Util.AppDir);
            File.WriteAllText(FilePath, Util.Json.Serialize(this));
        }

        [ScriptIgnore]
        public string Problem
        {
            get
            {
                if (string.IsNullOrEmpty(ServerUrl)) return "Server URL is empty";
                if (Token == "") return "Sign in with your email and password";
                if (string.IsNullOrEmpty(ProjectId)) return "Project is empty";
                if (ProjectPassword == "") return "Project password is empty";
                if (!Directory.Exists(LocalFolder)) return "Local folder doesn't exist";
                return null;
            }
        }
    }
}
