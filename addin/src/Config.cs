using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace SolidSync
{
    // Saved to %APPDATA%\SolidSync\config.json. The team key is encrypted with Windows DPAPI (this user only).
    public class Config
    {
        public string ServerUrl = "http://localhost:8080";
        public string UserName = Environment.UserName;
        public string ProjectId = "";
        public string LocalFolder = "";
        public string TeamKeyProtected = "";
        public int AutoSaveSeconds = 10; // save project files this long after they become unsaved; 0 = off

        [ScriptIgnore]
        public string TeamKey
        {
            get
            {
                if (string.IsNullOrEmpty(TeamKeyProtected)) return "";
                try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(TeamKeyProtected), null, DataProtectionScope.CurrentUser)); }
                catch { return ""; }
            }
            set
            {
                TeamKeyProtected = string.IsNullOrEmpty(value) ? "" :
                    Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
            }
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
                if (TeamKey == "") return "Team key is empty";
                if (string.IsNullOrEmpty(UserName)) return "Your name is empty";
                if (string.IsNullOrEmpty(ProjectId)) return "Project is empty";
                if (!Directory.Exists(LocalFolder)) return "Local folder doesn't exist";
                return null;
            }
        }
    }
}
