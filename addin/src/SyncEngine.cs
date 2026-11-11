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
        public bool Draft;          // saves go to private drafts on the server until published
        public string DraftHash;    // last draft content uploaded
        public long DraftSize, DraftMTime;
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
        public int Notes;                                 // comments on the file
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
        public Func<string, byte[]> PreviewProvider;         // project path -> STL bytes exported on save (for the web viewer), or null
        public volatile string Activity;                     // "Downloading X 45%" while a transfer runs, else null
        volatile List<string> openPaths = new List<string>();
        readonly Dictionary<string, DateTime> closedSince = new Dictionary<string, DateTime>(); // my locked files not open in SOLIDWORKS
        DateTime lastProgress;

        Action<long, long> ProgressFor(string verb, string rel)
        {
            return (done, total) =>
            {
                if ((DateTime.UtcNow - lastProgress).TotalMilliseconds < 250 && done != total) return;
                lastProgress = DateTime.UtcNow;
                Activity = verb + " " + Path.GetFileName(rel) + (total > 0 ? " " + (100 * done / total) + "%" : " " + (done / 1024) + " KB");
                RaiseChanged();
            };
        }

        // Text the server stores but can't read (encrypted in encrypted projects), as base64.
        public string Encode(string text)
        {
            EnsureVault();
            var b = System.Text.Encoding.UTF8.GetBytes(text);
            return Convert.ToBase64String(vault != null ? vault.Encrypt(b) : b);
        }

        static string Fail(Exception e)
        {
            var api = e as ApiException;
            if (api != null) return api.Status == 423 ? api.LockedBy + " is editing it right now." : api.Message;
            return e is WebException ? "Can't reach the SolidSync server: " + e.Message : e.Message;
        }

        // ---- version notes, comments, milestones, delete / rename (UI thread; return null or an error message)

        public string SetNote(string rel, int version, string text)
        {
            try { api.SetNote(rel, version, Encode(text)); return null; } catch (Exception e) { return Fail(e); }
        }

        public List<Dictionary<string, object>> Comments(string rel)
        {
            return ((IEnumerable)api.Comments(rel)["comments"]).Cast<Dictionary<string, object>>().ToList();
        }

        // "@Name" in the text notifies that teammate.
        public string AddComment(string rel, string text)
        {
            var to = System.Text.RegularExpressions.Regex.Matches(text, @"@([\w.\-]+)").Cast<System.Text.RegularExpressions.Match>()
                .Select(m => m.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            try { api.AddComment(rel, Encode(text), to); wake.Set(); return null; } catch (Exception e) { return Fail(e); }
        }

        public List<Dictionary<string, object>> Milestones()
        {
            return ((IEnumerable)api.Milestones()["milestones"]).Cast<Dictionary<string, object>>().ToList();
        }

        public string CreateMilestone(string name)
        {
            try { api.CreateMilestone(name); Note("Milestone \"" + name + "\" saved"); return null; } catch (Exception e) { return Fail(e); }
        }

        // Writes every file of a milestone, at its version then, into a separate folder. Returns null or an error message.
        public string DownloadMilestone(Dictionary<string, object> files, string folder, Action<int, int> progress)
        {
            try
            {
                EnsureVault();
                var i = 0;
                foreach (var kv in files)
                {
                    var target = Path.Combine(folder, kv.Key.Replace('/', '\\'));
                    if (!Path.GetFullPath(target).StartsWith(Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    var tmp = target + ".download";
                    api.Download(kv.Key, tmp, Convert.ToInt32(kv.Value));
                    if (vault != null) File.WriteAllBytes(tmp, vault.Decrypt(File.ReadAllBytes(tmp)));
                    if (File.Exists(target)) File.Delete(target);
                    File.Move(tmp, target);
                    if (progress != null) progress(++i, files.Count);
                }
                return null;
            }
            catch (Exception e) { return Fail(e); }
        }

        // Delete for everyone: nothing is erased (it can be restored from History); teammates' copies move to .solidsync\deleted.
        public string Delete(string rel)
        {
            try { api.Delete(rel); Note("Deleted " + rel + " for everyone (restore it from History)"); wake.Set(); return null; }
            catch (Exception e) { return Fail(e); }
        }

        public string Rename(string rel, string newRel)
        {
            try { api.Rename(rel, newRel); Note("Renamed " + rel + " to " + newRel); wake.Set(); return null; }
            catch (Exception e) { return Fail(e); }
        }

        // ---- draft mode: while on, your saves are kept on the server privately; Publish makes them a normal version.

        public bool IsDraft(string rel)
        {
            FileState st;
            lock (gate) return rel != null && state.TryGetValue(Key(rel), out st) && st.Draft;
        }

        public string StartDraft(string rel)
        {
            var key = Key(rel);
            lock (gate)
            {
                FileState st;
                if (!myLocks.ContainsKey(key)) return "Lock " + Path.GetFileName(rel) + " first.";
                if (!state.TryGetValue(key, out st)) return Path.GetFileName(rel) + " isn't uploaded yet.";
                st.Draft = true;
            }
            Note("Draft mode on for " + rel + ": your saves stay private until you publish");
            SaveState();
            RaiseChanged();
            return null;
        }

        public void Publish(string rel)
        {
            var key = Key(rel);
            lock (gate)
            {
                FileState st;
                if (state.TryGetValue(key, out st)) { st.Draft = false; st.DraftHash = null; }
                savedNew.Add(key);
            }
            Note("Publishing " + rel + " to the team");
            wake.Set();
        }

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
                ReleaseIdleLocks();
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

        // A lock on a file you haven't had open in SOLIDWORKS for AutoReleaseMinutes is released (never drafts or unsaved work).
        void ReleaseIdleLocks()
        {
            if (Cfg.AutoReleaseMinutes <= 0) return;
            var open = new HashSet<string>(openPaths.Select(Key));
            List<string> mine;
            lock (gate) mine = myLocks.Keys.ToList();
            foreach (var key in mine)
            {
                if (open.Contains(key) || IsDraftKey(key)) { closedSince.Remove(key); continue; }
                DateTime since;
                if (!closedSince.TryGetValue(key, out since)) { closedSince[key] = DateTime.UtcNow; continue; }
                if ((DateTime.UtcNow - since).TotalMinutes < Cfg.AutoReleaseMinutes) continue;
                closedSince.Remove(key);
                ServerFile sf;
                lock (gate) server.TryGetValue(key, out sf);
                if (TryRelease(key)) Note("Released " + (sf != null ? sf.Path : key) + " (not open for " + Cfg.AutoReleaseMinutes + " min)");
            }
            foreach (var k in closedSince.Keys.ToList()) if (!mine.Contains(k)) closedSince.Remove(k);
        }

        bool IsDraftKey(string key)
        {
            FileState st;
            lock (gate) return state.TryGetValue(key, out st) && st.Draft;
        }

        void OnLive(Dictionary<string, object> m)
        {
            object v;
            if (m.TryGetValue("online", out v) && v is IEnumerable)
                lock (gate) online = ((IEnumerable)v).Cast<object>().Select(o => (string)o).ToList();
            var type = m.ContainsKey("type") ? (string)m["type"] : "";
            if (type == "file.updated" || type == "lock.changed" || type == "open.changed" || type == "lock.free" || type == "comment") wake.Set();
            if (type == "milestone" && m.ContainsKey("by") && (string)m["by"] != Cfg.UserName) Note(m["by"] + " saved milestone \"" + m["name"] + "\"");
            if (type == "nudge" || type == "lock.free" || type == "comment")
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
                if (f.ContainsKey("notes") && f["notes"] != null) sf.Notes = Convert.ToInt32(f["notes"]);
                srv[Key(sf.Path)] = sf;
            }
            var gone = resp.ContainsKey("deleted") && resp["deleted"] is IEnumerable
                ? ((IEnumerable)resp["deleted"]).Cast<Dictionary<string, object>>().ToList() : new List<Dictionary<string, object>>();
            lock (gate) deletedFiles = gone;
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

            // 0. deleted (or renamed away) for everyone: move my copy aside, never erase it
            foreach (var d in gone)
            {
                var key = Key((string)d["path"]);
                FileState st;
                lock (gate) state.TryGetValue(key, out st);
                if (st == null || !local.ContainsKey(key)) continue; // never synced here: leave it alone
                var full = Full(local[key]);
                try
                {
                    var dir = Path.Combine(Root, ".solidsync", "deleted");
                    Directory.CreateDirectory(dir);
                    var aside = Path.Combine(dir, Path.GetFileNameWithoutExtension(full) + "." + DateTime.Now.ToString("yyyyMMdd-HHmmss") + Path.GetExtension(full));
                    File.SetAttributes(full, File.GetAttributes(full) & ~FileAttributes.ReadOnly);
                    File.Move(full, aside);
                    lock (gate) { state.Remove(key); myLocks.Remove(key); }
                    local.Remove(key);
                    Note((d["author"] as string ?? "Someone") + " deleted " + d["path"] + ". Your copy is in .solidsync\\deleted");
                }
                catch (IOException) { local.Remove(key); } // open in SOLIDWORKS: try again next round
                catch (UnauthorizedAccessException) { local.Remove(key); }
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
                if (st != null && st.Draft && st.DraftSize == fi.Length && st.DraftMTime == fi.LastWriteTimeUtc.Ticks) continue;
                bool wanted;
                lock (gate) wanted = savedNew.Remove(key);
                if (st == null && sf == null && !includeNew && !wanted) continue; // new file: waits for "Upload new files"
                byte[] data;
                try { data = Util.ReadShared(full); }
                catch (IOException) { continue; } // being written right now; next round
                var hash = Id(data);
                if (st != null && hash == st.Hash) { Track(key, st.Version, hash, fi); continue; } // only timestamp changed
                if (st != null && st.Draft)
                {
                    if (hash != st.DraftHash)
                        try
                        {
                            var d = api.UploadDraft(rel, vault != null ? vault.Encrypt(data) : data, ProgressFor("Saving draft", rel));
                            Util.Log("draft " + rel + " #" + d["n"]);
                        }
                        catch (ApiException e) { Note("Draft of " + rel + " not saved: " + e.Message); continue; }
                        finally { Activity = null; }
                    fi.Refresh();
                    lock (gate) { st.DraftHash = hash; st.DraftSize = fi.Length; st.DraftMTime = fi.LastWriteTimeUtc.Ticks; }
                    continue;
                }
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
                    Dictionary<string, object> r;
                    try { r = api.Upload(rel, vault != null ? vault.Encrypt(data) : data, baseVersion, vault != null ? hash : null, ProgressFor("Uploading", rel)); }
                    finally { Activity = null; }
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
                    var pp = PreviewProvider;
                    var stl = pp != null && !r.ContainsKey("unchanged") ? pp(rel) : null;
                    if (stl != null)
                        try { api.UploadPreview(rel, Convert.ToInt32(r["version"]), vault != null ? vault.Encrypt(stl) : stl); }
                        catch (Exception ex) { Util.Log("preview for " + rel + ": " + ex.Message); }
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
                if (exists && st.Draft) continue; // my private edits win until I publish (a clash then makes a conflict copy)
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
                try { api.Download(sf.Path, tmp, 0, ProgressFor("Downloading", sf.Path)); }
                finally { Activity = null; }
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
            {
                FileState old;
                var draft = state.TryGetValue(key, out old) && old.Draft; // draft mode survives a resync
                state[key] = new FileState { Version = version, Hash = hash, Size = fi.Length, MTime = fi.LastWriteTimeUtc.Ticks, Draft = draft };
            }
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
        List<Dictionary<string, object>> deletedFiles = new List<Dictionary<string, object>>();
        public List<Dictionary<string, object>> Deleted() { lock (gate) return deletedFiles.ToList(); } // path, version, author, deletedAt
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
