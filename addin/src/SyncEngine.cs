using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;

namespace SolidSync
{
    public class FileState
    {
        public int Version;
        public string Hash;
        public long Size;
        public long MTime;          // LastWriteTimeUtc ticks when last synced
        public string ConflictHash; // local content already saved as a conflict copy
    }

    public class ServerFile
    {
        public string Path;
        public int Version;
        public string Hash;
        public string Author;
        public string LockedBy;
        public long UpdatedAt; // ms since 1970, server time of the last save
        public List<string> OpenBy = new List<string>(); // people who have it open in SOLIDWORKS right now
    }

    // Keeps <LocalFolder> in step with the server. All network/disk work runs on one worker thread,
    // except TryLock/Release which the add-in calls directly when the user starts or stops editing.
    public class SyncEngine
    {
        public readonly Config Cfg;
        readonly Api api;
        readonly LiveConnection live;
        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);

        Dictionary<string, FileState> state = new Dictionary<string, FileState>();
        Dictionary<string, ServerFile> server = new Dictionary<string, ServerFile>();
        readonly Dictionary<string, DateTime> myLocks = new Dictionary<string, DateTime>(); // key -> when taken (UTC)
        readonly List<string> pendingRelease = new List<string>();
        readonly HashSet<string> savedNew = new HashSet<string>();
        readonly List<string> notes = new List<string>();
        List<string> online = new List<string>();
        Thread worker;
        volatile bool stopping, uploadNew;
        string lastLoggedStatus;
        Vault vault;           // null for an unencrypted (older) project
        bool vaultReady;

        public bool Connected;
        public string Status = "Starting...";
        public event Action Changed;           // fires on a background thread
        public Action<string, int, int, string> FileReplaced; // (full path, old version, new version, author) of a file we overwrote
        public volatile bool Paused;           // hold teammates' updates (uploads and locks still work)
        public event Action<string, string, string> Alert;   // (type "nudge"|"lock.free", file path, who asked) for me; fires on a background thread
        public Func<string, string> MetaProvider;            // project path -> change details (feature list JSON) captured when the file was saved
        volatile List<string> openPaths = new List<string>();

        // Tell the server which project files are open in SOLIDWORKS (shown to teammates as "who has it open").
        public void SetOpen(List<string> rels)
        {
            var now = rels.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
            if (now.SequenceEqual(openPaths.OrderBy(x => x, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase)) return;
            openPaths = rels.ToList();
            wake.Set();
        }

        // "Ask to release": nudges whoever holds the lock; you're told when it frees up. Returns null on success, else a message.
        public string Nudge(string rel)
        {
            try { api.Nudge(rel); Note("Asked the editor of " + rel + " to release it; you'll be told when it's free"); return null; }
            catch (ApiException e) { return e.Message; }
            catch (WebException e) { return "Can't reach the SolidSync server: " + e.Message; }
        }

        // Reads a version's change details, as returned by the history call (null if there are none or they can't be read).
        public string DecodeMeta(object b64)
        {
            var s = b64 as string;
            if (string.IsNullOrEmpty(s)) return null;
            try
            {
                var bytes = Convert.FromBase64String(s);
                if (vault != null) bytes = vault.Decrypt(bytes);
                return System.Text.Encoding.UTF8.GetString(bytes);
            }
            catch (Exception) { return null; }
        }

        public SyncEngine(Config cfg)
        {
            Cfg = cfg;
            api = new Api(cfg);
            live = new LiveConnection(cfg);
        }

        string Root { get { return Path.GetFullPath(Cfg.LocalFolder).TrimEnd('\\') + "\\"; } }
        // One record per project: switching a folder to another project must not count its files as already uploaded.
        string StateFile { get { return Path.Combine(Root, ".solidsync", "state-" + Cfg.ProjectId + ".json"); } }
        string Full(string rel) { return Path.Combine(Root, rel.Replace('/', '\\')); }
        static string Key(string rel) { return rel.ToLowerInvariant(); }

        // Project-relative path with '/' or null if the file isn't synced (outside folder, temp, conflict copy).
        public string Rel(string full)
        {
            if (string.IsNullOrEmpty(full)) return null;
            try { full = Path.GetFullPath(full); } catch { return null; }
            if (!full.StartsWith(Root, StringComparison.OrdinalIgnoreCase)) return null;
            var rel = full.Substring(Root.Length).Replace('\\', '/');
            var name = Path.GetFileName(rel);
            if (rel.StartsWith(".solidsync/", StringComparison.OrdinalIgnoreCase) || name.StartsWith("~$")
                || name.IndexOf(".conflict-", StringComparison.OrdinalIgnoreCase) >= 0) return null;
            return rel;
        }

        // ---------------- lifecycle

        public void Start()
        {
            LoadState();
            live.Message += OnLive;
            live.ConnectedChanged += c => { Connected = c; if (c) wake.Set(); RaiseChanged(); };
            live.Start();
            worker = new Thread(Loop) { IsBackground = true, Name = "SolidSync sync" };
            worker.Start();
        }

        public void Stop()
        {
            stopping = true;
            live.Stop();
            wake.Set();
            if (worker != null) worker.Join(20000); // worker does a last sync and releases locks
        }

        public void RequestSync() { wake.Set(); }
        public void RequestUploadNew() { uploadNew = true; wake.Set(); }
        // Saved from SOLIDWORKS: upload even if it's a brand-new file (Save As into the project folder).
        public void UploadAfterSave(string full)
        {
            var rel = Rel(full);
            if (rel != null) lock (gate) savedNew.Add(Key(rel));
            wake.Set();
        }
        public void ReleaseWhenSynced(string full)
        {
            lock (gate) if (!pendingRelease.Contains(full, StringComparer.OrdinalIgnoreCase)) pendingRelease.Add(full);
            wake.Set();
        }

        void Loop()
        {
            while (!stopping)
            {
                wake.WaitOne(30000); // heartbeat every 30 s, sooner when woken
                if (stopping) break;
                RunOnce();
            }
            try
            {
                SyncNow(false);
                List<string> mine;
                lock (gate) mine = myLocks.Keys.ToList();
                foreach (var key in mine) TryRelease(key);
            }
            catch (Exception e) { Util.Log("final sync: " + e.Message); }
            SaveState();
        }

        void RunOnce()
        {
            try
            {
                api.Heartbeat(openPaths);
                var includeNew = uploadNew;
                uploadNew = false;
                SyncNow(includeNew);
                List<string> rel;
                lock (gate) { rel = pendingRelease.ToList(); }
                foreach (var full in rel)
                {
                    var r = Rel(full);
                    if (r == null || TryRelease(Key(r))) lock (gate) pendingRelease.Remove(full);
                }
                Status = "Up to date (" + DateTime.Now.ToString("HH:mm:ss") + ")";
            }
            catch (VaultException e) { Status = e.Message + ": open Settings"; }
            catch (ApiException e)
            {
                Status = e.Status == 404 ? "Project '" + Cfg.ProjectId + "' not found on server"
                    : e.Status == 401 ? "Signed out: open Settings and sign in again" : "Server error: " + e.Message;
            }
            catch (WebException e) { Status = "Offline: " + e.Message; }
            catch (Exception e) { Status = "Sync error: " + e.Message; Util.Log("sync: " + e); }
            if (Status != lastLoggedStatus && !Status.StartsWith("Up to date")) Util.Log("status: " + Status);
            lastLoggedStatus = Status.StartsWith("Up to date") ? null : Status;
            SaveState();
            RaiseChanged();
        }

        void OnLive(Dictionary<string, object> m)
        {
            object v;
            if (m.TryGetValue("online", out v) && v is IEnumerable)
                lock (gate) online = ((IEnumerable)v).Cast<object>().Select(o => (string)o).ToList();
            var type = m.ContainsKey("type") ? (string)m["type"] : "";
            if (type == "file.updated" || type == "lock.changed" || type == "open.changed" || type == "lock.free") wake.Set();
            if (type == "nudge" || type == "lock.free")
            {
                var to = m.ContainsKey("to") ? m["to"] as IEnumerable : null;
                var h = Alert;
                if (to != null && h != null && to.Cast<object>().Any(o => (string)o == Cfg.UserName))
                    h(type, m.ContainsKey("path") ? (string)m["path"] : "", m.ContainsKey("from") ? m["from"] as string : null);
            }
            RaiseChanged();
        }

        // ---------------- sync

        // Opens the project's encryption on first use. A wrong project password throws VaultException and nothing syncs.
        void EnsureVault()
        {
            if (vaultReady) return;
            var meta = api.ProjectMeta();
            var salt = meta["salt"] as string;
            if (salt != null) vault = Vault.Open(Cfg.ProjectPassword, salt, (string)meta["check"]);
            vaultReady = true;
        }

        // Content id: a keyed hash for encrypted projects (the server never sees plaintext or its plain hash), SHA-256 otherwise.
        string Id(byte[] data) { return vault != null ? vault.Id(data) : Util.Sha256(data); }

        void SyncNow(bool includeNew)
        {
            EnsureVault();
            var listedAt = DateTime.UtcNow;
            var resp = api.ListFiles();
            var srv = new Dictionary<string, ServerFile>();
            foreach (Dictionary<string, object> f in (IEnumerable)resp["files"])
            {
                var sf = new ServerFile
                {
                    Path = (string)f["path"], Version = Convert.ToInt32(f["version"]), Hash = (string)f["hash"],
                    Author = f["author"] as string, LockedBy = f["lockedBy"] as string,
                    UpdatedAt = f["updatedAt"] == null ? 0 : Convert.ToInt64(f["updatedAt"])
                };
                if (f.ContainsKey("openBy") && f["openBy"] is IEnumerable) sf.OpenBy = ((IEnumerable)f["openBy"]).Cast<object>().Select(o => (string)o).ToList();
                srv[Key(sf.Path)] = sf;
            }
            lock (gate)
            {
                server = srv;
                online = ((IEnumerable)resp["online"]).Cast<object>().Select(o => (string)o).ToList();
                // Server is the truth for locks older than this listing; keep ones taken after it.
                foreach (var key in myLocks.Keys.ToList())
                {
                    ServerFile sf;
                    if (myLocks[key] < listedAt && (!srv.TryGetValue(key, out sf) || sf.LockedBy != Cfg.UserName)) myLocks.Remove(key);
                }
                foreach (var sf in srv.Values)
                    if (sf.LockedBy == Cfg.UserName && !myLocks.ContainsKey(Key(sf.Path))) myLocks[Key(sf.Path)] = listedAt;
            }

            var local = new Dictionary<string, string>();
            foreach (var full in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                var rel = Rel(full);
                if (rel != null) local[Key(rel)] = rel;
            }

            // 1. upload local changes
            foreach (var kv in local)
            {
                var key = kv.Key;
                var rel = kv.Value;
                var full = Full(rel);
                FileState st;
                lock (gate) state.TryGetValue(key, out st);
                ServerFile sf;
                srv.TryGetValue(key, out sf);
                var fi = new FileInfo(full);
                if (st != null && st.Size == fi.Length && st.MTime == fi.LastWriteTimeUtc.Ticks) continue;
                bool wanted;
                lock (gate) wanted = savedNew.Remove(key);
                if (st == null && sf == null && !includeNew && !wanted) continue; // new file: waits for "Upload new files"
                byte[] data;
                try { data = Util.ReadShared(full); }
                catch (IOException) { continue; } // being written right now; next round
                var hash = Id(data);
                if (st != null && hash == st.Hash) { Track(key, st.Version, hash, fi); continue; } // only timestamp changed
                if (sf != null && hash == sf.Hash) { Track(key, sf.Version, hash, fi); continue; }
                if (st != null && hash == st.ConflictHash) continue; // already copied aside; download pass replaces it
                var baseVersion = st != null ? st.Version : 0;
                if (sf != null && sf.Version > baseVersion) { Conflict(key, full, data, hash, sf); continue; }
                if (sf != null && sf.LockedBy != null && sf.LockedBy != Cfg.UserName)
                {
                    Note(rel + " changed here but " + sf.LockedBy + " has it locked; not uploaded");
                    continue;
                }
                try
                {
                    var r = api.Upload(rel, vault != null ? vault.Encrypt(data) : data, baseVersion, vault != null ? hash : null);
                    Track(key, Convert.ToInt32(r["version"]), hash, fi);
                    srv[key] = new ServerFile { Path = (string)r["path"], Version = Convert.ToInt32(r["version"]), Hash = hash,
                        Author = Cfg.UserName, LockedBy = sf != null ? sf.LockedBy : null,
                        UpdatedAt = Convert.ToInt64(r["updatedAt"]) };
                    Util.Log("uploaded " + rel + " v" + r["version"]);
                    var mp = MetaProvider;
                    var meta = mp != null && !r.ContainsKey("unchanged") ? mp(rel) : null;
                    if (meta != null)
                        try
                        {
                            var mb = System.Text.Encoding.UTF8.GetBytes(meta);
                            api.SetMeta(rel, Convert.ToInt32(r["version"]), Convert.ToBase64String(vault != null ? vault.Encrypt(mb) : mb));
                        }
                        catch (Exception ex) { Util.Log("change details for " + rel + ": " + ex.Message); }
                }
                catch (ApiException e)
                {
                    if (e.Status == 409 && sf != null) Conflict(key, full, data, hash, sf);
                    else Note("Upload of " + rel + " failed: " + e.Message);
                }
            }

            // 2. download newer server versions
            foreach (var sf in srv.Values)
            {
                var key = Key(sf.Path);
                FileState st;
                lock (gate) state.TryGetValue(key, out st);
                var full = Full(local.ContainsKey(key) ? local[key] : sf.Path);
                var exists = File.Exists(full);
                if (exists && st == null) continue; // read failed above; next round
                if (exists && st.Version >= sf.Version) continue;
                if (exists && Paused) continue; // shows as "vN (have vM)" until unpaused
                if (exists && st.ConflictHash == null)
                {
                    var fi = new FileInfo(full);
                    if (st.Size != fi.Length || st.MTime != fi.LastWriteTimeUtc.Ticks) continue; // unsynced local edit; upload pass handles it
                }
                Download(key, full, sf, exists);
            }

            // 3. read-only unless I hold the lock
            List<string> keys;
            lock (gate) keys = state.Keys.ToList();
            foreach (var key in keys)
            {
                if (!srv.ContainsKey(key)) continue;
                var full = Full(local.ContainsKey(key) ? local[key] : srv[key].Path);
                bool mine;
                lock (gate) mine = myLocks.ContainsKey(key);
                SetReadOnly(full, !mine);
            }
        }

        void Download(string key, string full, ServerFile sf, bool exists)
        {
            var tmpDir = Path.Combine(Root, ".solidsync", "tmp");
            Directory.CreateDirectory(tmpDir);
            var tmp = Path.Combine(tmpDir, Guid.NewGuid().ToString("N"));
            int oldVersion;
            lock (gate) { FileState st; oldVersion = state.TryGetValue(key, out st) ? st.Version : 0; }
            try
            {
                api.Download(sf.Path, tmp);
                var plain = File.ReadAllBytes(tmp);
                if (vault != null) { plain = vault.Decrypt(plain); File.WriteAllBytes(tmp, plain); }
                if (Id(plain) != sf.Hash) { Util.Log("hash mismatch downloading " + sf.Path); return; }
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                if (exists) File.SetAttributes(full, File.GetAttributes(full) & ~FileAttributes.ReadOnly);
                try { File.Copy(tmp, full, true); }
                catch (IOException e)
                {
                    Note(sf.Path + " v" + sf.Version + " is waiting: file is busy (" + e.Message.Trim() + ")");
                    return;
                }
                Track(key, sf.Version, sf.Hash, new FileInfo(full));
                Util.Log("downloaded " + sf.Path + " v" + sf.Version);
                if (exists)
                {
                    Note((sf.Author ?? "someone") + " updated " + sf.Path + " (v" + sf.Version + ")");
                    var h = FileReplaced;
                    if (h != null) h(full, oldVersion, sf.Version, sf.Author);
                }
            }
            catch (Exception e) { Note("Download of " + sf.Path + " failed: " + e.Message); }
            finally { try { File.Delete(tmp); } catch { } }
        }

        void Conflict(string key, string full, byte[] data, string hash, ServerFile sf)
        {
            var copy = Path.Combine(Path.GetDirectoryName(full), Path.GetFileNameWithoutExtension(full) + ".conflict-"
                + Cfg.UserName + "-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + Path.GetExtension(full));
            File.WriteAllBytes(copy, data);
            lock (gate)
            {
                FileState st;
                if (!state.TryGetValue(key, out st)) state[key] = st = new FileState();
                st.ConflictHash = hash;
            }
            Note("Conflict on " + sf.Path + ": " + (sf.Author ?? "someone") + " saved v" + sf.Version
                + " first. Your copy is kept as " + Path.GetFileName(copy));
        }

        void Track(string key, int version, string hash, FileInfo fi)
        {
            fi.Refresh();
            lock (gate)
                state[key] = new FileState { Version = version, Hash = hash, Size = fi.Length, MTime = fi.LastWriteTimeUtc.Ticks };
        }

        static void SetReadOnly(string full, bool ro)
        {
            try
            {
                if (!File.Exists(full)) return;
                var a = File.GetAttributes(full);
                var want = ro ? a | FileAttributes.ReadOnly : a & ~FileAttributes.ReadOnly;
                if (want != a) File.SetAttributes(full, want);
            }
            catch (Exception e) { Util.Log("attributes " + full + ": " + e.Message); }
        }

        // ---------------- locks (called from the SOLIDWORKS thread: short timeouts)

        // Returns null when the user may edit, otherwise a message saying why not.
        public string TryLock(string full)
        {
            var rel = Rel(full);
            if (rel == null) return null;
            var key = Key(rel);
            FileState st;
            ServerFile sf;
            lock (gate)
            {
                if (myLocks.ContainsKey(key)) { SetReadOnly(full, false); return null; }
                state.TryGetValue(key, out st);
                server.TryGetValue(key, out sf);
            }
            if (sf == null) return null; // not uploaded yet: nobody else can have it
            try { api.Lock(rel, st != null ? st.Version : 0); }
            catch (ApiException e)
            {
                if (e.Status == 423) return e.LockedBy + " is editing " + Path.GetFileName(rel) + " right now.";
                if (e.Status == 409)
                {
                    wake.Set();
                    return "A newer version of " + Path.GetFileName(rel) + " exists. " + (Paused
                        ? "Untick \"Pause updates\" to get it, then try again."
                        : "SolidSync is downloading it; try again in a moment.");
                }
                return "SolidSync: " + e.Message;
            }
            catch (WebException e) { return "Can't reach the SolidSync server (" + e.Message + "), so the file stays read-only."; }
            lock (gate) { myLocks[key] = DateTime.UtcNow; sf.LockedBy = Cfg.UserName; }
            SetReadOnly(full, false);
            RaiseChanged();
            return null;
        }

        // Releases only once every saved change is uploaded. Returns true when released (or nothing to release).
        bool TryRelease(string key)
        {
            FileState st;
            ServerFile sf;
            lock (gate)
            {
                if (!myLocks.ContainsKey(key)) return true;
                state.TryGetValue(key, out st);
                server.TryGetValue(key, out sf);
            }
            var full = Full(sf != null ? sf.Path : key);
            if (st != null && File.Exists(full))
            {
                var fi = new FileInfo(full);
                if (st.Size != fi.Length || st.MTime != fi.LastWriteTimeUtc.Ticks) return false; // unsynced edits: keep the lock
            }
            try { api.Unlock(sf != null ? sf.Path : key); }
            catch (Exception e) { Util.Log("unlock " + key + ": " + e.Message); return false; }
            lock (gate) { myLocks.Remove(key); if (sf != null) sf.LockedBy = null; }
            SetReadOnly(full, true);
            RaiseChanged();
            return true;
        }

        // ---------------- history / rollback (UI thread, short timeouts)

        public List<Dictionary<string, object>> History(string rel)
        {
            return ((IEnumerable)api.History(rel)["versions"]).Cast<Dictionary<string, object>>().ToList();
        }

        // Makes an old version the newest for everyone. Returns null on success, else a message.
        public string Restore(string rel, int version)
        {
            try
            {
                api.Restore(rel, version);
                Note("Restored " + rel + " to v" + version);
                wake.Set();
                return null;
            }
            catch (ApiException e)
            {
                return e.Status == 423 ? e.LockedBy + " is editing " + Path.GetFileName(rel) + ", so it can't be restored until they release it." : e.Message;
            }
            catch (WebException e) { return "Can't reach the SolidSync server: " + e.Message; }
        }

        // ---------------- queries for the UI / add-in

        public bool IsMine(string full)
        {
            var rel = Rel(full);
            lock (gate) return rel != null && myLocks.ContainsKey(Key(rel));
        }

        public List<ServerFile> Files() { lock (gate) return server.Values.OrderBy(f => f.Path).ToList(); }
        public List<string> Online() { lock (gate) return online.ToList(); }
        public List<string> Notes() { lock (gate) return notes.ToList(); }
        public int LocalVersion(string path)
        {
            FileState st;
            lock (gate) return state.TryGetValue(Key(path), out st) ? st.Version : 0;
        }
        public string FullPath(string rel) { return Full(rel); }

        public void Note(string msg)
        {
            Util.Log(msg);
            lock (gate)
            {
                notes.Insert(0, DateTime.Now.ToString("HH:mm ") + msg);
                if (notes.Count > 30) notes.RemoveAt(notes.Count - 1);
            }
        }

        void RaiseChanged()
        {
            var h = Changed;
            if (h != null) try { h(); } catch (Exception e) { Util.Log("ui refresh: " + e.Message); }
        }

        // ---------------- persistence

        void LoadState()
        {
            try
            {
                if (File.Exists(StateFile))
                    state = Util.Json.Deserialize<Dictionary<string, FileState>>(File.ReadAllText(StateFile)) ?? state;
            }
            catch (Exception e) { Util.Log("state load failed, starting fresh: " + e.Message); }
        }

        void SaveState()
        {
            try
            {
                var dir = Path.GetDirectoryName(StateFile);
                var di = Directory.CreateDirectory(dir);
                di.Attributes |= FileAttributes.Hidden;
                string json;
                lock (gate) json = Util.Json.Serialize(state);
                var tmp = StateFile + ".tmp";
                File.WriteAllText(tmp, json);
                if (File.Exists(StateFile)) File.Replace(tmp, StateFile, null);
                else File.Move(tmp, StateFile);
            }
            catch (Exception e) { Util.Log("state save: " + e.Message); }
        }
    }
}
