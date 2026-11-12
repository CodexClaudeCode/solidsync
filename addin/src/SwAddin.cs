using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorks.Interop.swpublished;

// File version only: AssemblyVersion stays 0.0.0.0 so the existing COM registration keeps loading the DLL without re-registering.
[assembly: System.Reflection.AssemblyFileVersion("2.0.0.0")]

namespace SolidSync
{
    [ComVisible(true)]
    [Guid("6F1E2C3A-9B7D-4E51-A0C2-5D8B1F3E7A91")]
    [ProgId("SolidSync.Addin")]
    public class SwAddin : ISwAddin
    {
        public const string Version = "2.0";   // shown next to the name in the panel
        SldWorks sw;
        TaskpaneView pane;
        internal TaskPaneControl Ui;
        internal SyncEngine Engine;
        internal Config Cfg;
        readonly List<DocHook> hooks = new List<DocHook>();
        readonly Dictionary<string, DateTime> warned = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        bool locking;
        Timer autoSave;
        bool prompting;
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> savedMeta = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
        string lastBusyCommand;

        // Saves project files you hold the lock on once they've had unsaved changes for AutoSaveSeconds,
        // but never in the middle of a command (sketch, feature dialog), which a save would interrupt.
        void AutoSaveTick()
        {
            if (Engine == null || Cfg.AutoSaveSeconds <= 0 || prompting) return; // never save while asking about broken mates
            int cmd;
            string title;
            bool uiActive;
            sw.GetRunningCommandInfo(out cmd, out title, out uiActive);
            var busy = cmd > 0 && (uiActive || !string.IsNullOrEmpty(title)); // nameless, UI-less "commands" show up while idle
            if (cmd > 0 && title != lastBusyCommand) Util.Log("autosave sees command " + cmd + " '" + title + "' ui=" + uiActive + (busy ? " (waits)" : " (ignored)"));
            lastBusyCommand = cmd > 0 ? title : null;
            foreach (var h in hooks.ToList())
            {
                var doc = h.Doc;
                if (!doc.GetSaveFlag() || doc.IsOpenedReadOnly() || Engine.Rel(doc.GetPathName()) == null) { h.DirtySince = null; continue; }
                if (h.DirtySince == null) { h.DirtySince = DateTime.Now; continue; }
                if ((DateTime.Now - h.DirtySince.Value).TotalSeconds < Cfg.AutoSaveSeconds) continue;
                if (busy || doc.SketchManager.ActiveSketch != null) continue;
                int errors = 0, warnings = 0;
                var ok = doc.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref errors, ref warnings);
                h.DirtySince = null;
                Util.Log("autosaved " + doc.GetPathName() + (ok ? "" : " FAILED errors=" + errors + " warnings=" + warnings));
            }
        }

        // ---------------- ISwAddin (SOLIDWORKS calls these on its UI thread)

        public bool ConnectToSW(object ThisSW, int Cookie)
        {
            try
            {
                sw = (SldWorks)ThisSW;
                sw.SetAddinCallbackInfo2(0, this, Cookie);
                Ui = new TaskPaneControl(this);
                Ui.DependencyProvider = Dependencies;
                var handle = Ui.Handle; // creates the window on this thread so BeginInvoke marshals here
                pane = sw.CreateTaskpaneView2(IconPath(), "SolidSync");
                pane.DisplayWindowFromHandlex64(handle.ToInt64());
                sw.FileOpenPostNotify += OnFileOpenPost;
                sw.DocumentLoadNotify2 += OnDocumentLoad;
                sw.FileNewNotify2 += OnFileNew;
                foreach (var d in (object[])sw.GetDocuments() ?? new object[0]) Hook((ModelDoc2)d);
                Util.Log("connected to SOLIDWORKS " + sw.RevisionNumber());
                StartEngine();
                autoSave = new Timer { Interval = 2000 }; // WinForms timer: ticks on the SOLIDWORKS thread
                autoSave.Tick += (s, e) => Safe(AutoSaveTick);
                autoSave.Start();
            }
            catch (Exception e) { Util.Log("ConnectToSW: " + e); }
            return true;
        }

        public bool DisconnectFromSW()
        {
            try
            {
                if (autoSave != null) autoSave.Dispose();
                StopEngine();
                sw.FileOpenPostNotify -= OnFileOpenPost;
                sw.DocumentLoadNotify2 -= OnDocumentLoad;
                sw.FileNewNotify2 -= OnFileNew;
                foreach (var h in hooks.ToList()) h.Unhook();
                hooks.Clear();
                if (pane != null) { pane.DeleteView(); Marshal.ReleaseComObject(pane); pane = null; }
                Ui.Dispose();
                Marshal.ReleaseComObject(sw);
                sw = null;
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            catch (Exception e) { Util.Log("DisconnectFromSW: " + e); }
            return true;
        }

        // ---------------- engine

        internal void StartEngine()
        {
            Cfg = Config.Load();
            var problem = Cfg.Problem;
            if (problem != null)
            {
                Engine = null;
                Util.Log("not started, setup needed: " + problem);
                Ui.ShowSetupNeeded(problem);
                return;
            }
            Util.Log("starting sync: " + Cfg.UserName + " (" + Cfg.Email + ") @ " + Cfg.ServerUrl + " project " + Cfg.ProjectId + " folder " + Cfg.LocalFolder);
            Engine = new SyncEngine(Cfg);
            var e = Engine;
            e.Changed += () => Ui.Post(() => { if (Engine == e) Ui.RefreshFrom(e); });
            e.FileReplaced = (full, oldV, newV, author) => Ui.Post(() => Reload(full, oldV, newV, author));
            e.Alert += (type, path, from) => Ui.Post(() => { if (Engine == e) Ui.ShowAlert(type, path, from); });
            e.MetaProvider = rel => { string m; return savedMeta.TryRemove(rel.ToLowerInvariant(), out m) ? m : null; };
            e.PreviewProvider = rel => { byte[] b; return savedPreview.TryRemove(rel.ToLowerInvariant(), out b) ? b : null; };
            e.Start();
            Ui.RefreshFrom(e);
        }

        internal void StopEngine()
        {
            if (Engine == null) return;
            var e = Engine;
            Engine = null;
            e.Stop();
        }

        // ---------------- SOLIDWORKS events

        int OnFileOpenPost(string fileName)
        {
            Safe(() => { var d = sw.GetOpenDocumentByName(fileName) as ModelDoc2; if (d != null) Hook(d); });
            return 0;
        }

        int OnDocumentLoad(string docTitle, string docPath)
        {
            Safe(() => { var d = sw.GetOpenDocumentByName(string.IsNullOrEmpty(docPath) ? docTitle : docPath) as ModelDoc2; if (d != null) Hook(d); });
            return 0;
        }

        // File > New documents fire neither of the events above; without this their first save is never seen.
        int OnFileNew(object newDoc, int docType, string templateName)
        {
            Safe(() => { var d = newDoc as ModelDoc2; if (d != null) Hook(d); });
            return 0;
        }

        void Hook(ModelDoc2 doc)
        {
            if (hooks.Any(h => h.Doc == doc)) return;
            hooks.Add(new DocHook(this, doc));
        }

        internal void OnSaved(DocHook h, string fileName)
        {
            Safe(() =>
            {
                h.Path = string.IsNullOrEmpty(fileName) ? h.Doc.GetPathName() : fileName;
                var rel = Engine != null ? Engine.Rel(h.Path) : null;
                if (rel == null) return;
                savedMeta[rel.ToLowerInvariant()] = CaptureFeatures(h.Doc); // read now, on the SOLIDWORKS thread; the upload attaches it
                if (Cfg.ExportPreviews) ExportPreview(h.Doc, rel);
                if (h.Doc.GetType() == (int)swDocumentTypes_e.swDocPART && !Engine.IsDraft(rel)) SafeEditCheck(h.Doc, rel);
                Engine.UploadAfterSave(h.Path);
            });
        }

        // Mate errors per open assembly when you took a lock, so a save can be judged against how things were before you edited.
        readonly Dictionary<string, int> mateBaseline = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> brokenOk = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        List<ModelDoc2> AssembliesUsing(ModelDoc2 part)
        {
            var path = part.GetPathName();
            return ((object[])sw.GetDocuments() ?? new object[0]).Cast<ModelDoc2>()
                .Where(d => d.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY)
                .Where(d => (((AssemblyDoc)d).GetComponents(false) as object[] ?? new object[0]).Cast<Component2>()
                    .Any(c => string.Equals(c.GetPathName(), path, StringComparison.OrdinalIgnoreCase)))
                .ToList();
        }

        void RememberMates()
        {
            foreach (var a in ((object[])sw.GetDocuments() ?? new object[0]).Cast<ModelDoc2>().Where(d => d.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY))
                if (!mateBaseline.ContainsKey(a.GetPathName())) mateBaseline[a.GetPathName()] = CountMateErrors(a);
        }

        // Before your part goes to the team: if it breaks mates in an open assembly, offer to keep it as a private draft.
        void SafeEditCheck(ModelDoc2 part, string rel)
        {
            if (prompting) return;
            var broken = new List<string>();
            foreach (var a in AssembliesUsing(part))
            {
                var before = CountMateErrors(a);
                int baseline;
                if (!mateBaseline.TryGetValue(a.GetPathName(), out baseline)) baseline = before;
                a.EditRebuild3();
                var added = CountMateErrors(a) - baseline;
                if (added > 0) broken.Add(added + " mate" + (added == 1 ? "" : "s") + " in " + Path.GetFileName(a.GetPathName()));
            }
            if (broken.Count == 0) return;
            var sig = string.Join(", ", broken);
            string ok;
            if (brokenOk.TryGetValue(rel, out ok) && ok == sig) return; // already said "share anyway" for exactly this
            prompting = true;
            try
            {
                var answer = sw.SendMsgToUser2("SolidSync: this save of " + Path.GetFileName(rel) + " breaks " + sig + ".\n\n"
                    + "Yes = share it with the team anyway.\nNo = keep it as a private draft until you fix the mates (Publish when ready).",
                    (int)swMessageBoxIcon_e.swMbWarning, (int)swMessageBoxBtn_e.swMbYesNo);
                if (answer == (int)swMessageBoxResult_e.swMbHitYes) brokenOk[rel] = sig;
                else
                {
                    var err = Engine.StartDraft(rel);
                    if (err != null) sw.SendMsgToUser2("SolidSync: " + err, (int)swMessageBoxIcon_e.swMbWarning, (int)swMessageBoxBtn_e.swMbOk);
                }
            }
            finally { prompting = false; }
        }

        // An STL copy for the web viewer, at most once a minute per file (autosave saves often).
        readonly Dictionary<string, DateTime> lastExport = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> savedPreview = new System.Collections.Concurrent.ConcurrentDictionary<string, byte[]>();

        void ExportPreview(ModelDoc2 doc, string rel)
        {
            var type = doc.GetType();
            if (type != (int)swDocumentTypes_e.swDocPART && type != (int)swDocumentTypes_e.swDocASSEMBLY) return;
            DateTime last;
            if (lastExport.TryGetValue(rel, out last) && (DateTime.Now - last).TotalSeconds < 60) return;
            lastExport[rel] = DateTime.Now;
            var tmp = Path.Combine(Path.GetTempPath(), "solidsync-" + Guid.NewGuid().ToString("N") + ".stl");
            try
            {
                int errors = 0, warnings = 0;
                var ok = doc.Extension.SaveAs(tmp, (int)swSaveAsVersion_e.swSaveAsCurrentVersion, (int)swSaveAsOptions_e.swSaveAsOptions_Copy | (int)swSaveAsOptions_e.swSaveAsOptions_Silent,
                    null, ref errors, ref warnings);
                if (ok && File.Exists(tmp)) savedPreview[rel.ToLowerInvariant()] = File.ReadAllBytes(tmp);
                else Util.Log("preview export of " + rel + " failed: errors=" + errors);
            }
            catch (Exception e) { Util.Log("preview export of " + rel + ": " + e.Message); }
            finally { try { File.Delete(tmp); } catch { } }
        }

        // The feature tree as JSON (name, type, dimensions), used to describe what changed between two saves.
        static string CaptureFeatures(ModelDoc2 doc)
        {
            var list = new List<object>();
            try
            {
                for (var f = (Feature)doc.FirstFeature(); f != null && list.Count < 600; f = (Feature)f.GetNextFeature())
                {
                    var t = f.GetTypeName2();
                    if (t.IndexOf("Folder", StringComparison.Ordinal) >= 0 || t == "RefPlane" || t == "OriginProfileFeature" || t == "DetailCabinet") continue;
                    var dims = new Dictionary<string, object>();
                    try
                    {
                        for (var dd = f.GetFirstDisplayDimension() as DisplayDimension; dd != null && dims.Count < 8; dd = f.GetNextDisplayDimension(dd) as DisplayDimension)
                        {
                            var d = dd.GetDimension2(0);
                            if (d == null) continue;
                            var type = d.GetType();
                            var angular = type == (int)swDimensionType_e.swAngularDimension;
                            dims[d.Name + "|" + (angular ? "°" : "mm")] = angular ? d.SystemValue * 180.0 / Math.PI : d.SystemValue * 1000.0;
                        }
                    }
                    catch (Exception) { /* a feature with no readable dimensions is still listed */ }
                    list.Add(new Dictionary<string, object> { { "n", f.Name }, { "t", t }, { "d", dims } });
                }
            }
            catch (Exception e) { Util.Log("feature list: " + e.Message); }
            return Util.Json.Serialize(new Dictionary<string, object> { { "f", list } });
        }

        // The user changed a read-only (not locked) file: try to take the lock so they can save.
        internal void OnModified(DocHook h)
        {
            Safe(() =>
            {
                if (Engine == null || locking || DateTime.Now < h.QuietUntil) return;
                var doc = h.Doc;
                var path = doc.GetPathName();
                if (Engine.Rel(path) == null || !doc.IsOpenedReadOnly() || !IsUserEditing(doc)) return;
                DateTime until;
                if (warned.TryGetValue(path, out until) && DateTime.Now < until) return;
                locking = true;
                try { TakeLock(doc, path); }
                finally { locking = false; }
            });
        }

        internal void OnDestroyed(DocHook h)
        {
            Safe(() =>
            {
                h.Unhook();
                hooks.Remove(h);
                if (Engine != null && Engine.IsMine(h.Path)) Engine.ReleaseWhenSynced(h.Path);
            });
        }

        // ---------------- actions

        bool TakeLock(ModelDoc2 doc, string path)
        {
            var err = Engine.TryLock(path);
            if (err == null)
            {
                try { RememberMates(); } catch (Exception e) { Util.Log("mate baseline: " + e.Message); }
                if (doc != null && doc.IsOpenedReadOnly())
                {
                    var dirty = doc.GetSaveFlag();
                    // SetReadOnlyState is ignored for parts that an open assembly also uses; reopening writable works,
                    // but only when there's nothing unsaved to lose.
                    if (!dirty)
                    {
                        var h = hooks.FirstOrDefault(x => x.Doc == doc);
                        if (h != null) h.QuietUntil = DateTime.Now.AddSeconds(5);
                        var r = doc.ReloadOrReplace(false, path, true);
                        Util.Log("reopen writable " + path + " -> " + r);
                    }
                    if (doc.IsOpenedReadOnly())
                    {
                        var ok = doc.SetReadOnlyState(false);
                        Util.Log("make editable " + path + " (unsaved changes: " + dirty + ") -> " + ok);
                    }
                    if (doc.IsOpenedReadOnly())
                        sw.SendMsgToUser2("SolidSync: you have the lock on " + Path.GetFileName(path) + ", but SOLIDWORKS kept it read-only."
                            + (dirty ? "\n\nUse File > Save As to keep your changes, then reopen the file." : "\n\nClose and reopen the file to edit it."),
                            (int)swMessageBoxIcon_e.swMbWarning, (int)swMessageBoxBtn_e.swMbOk);
                }
                warned.Remove(path);
                Ui.RefreshFrom(Engine);
                return true;
            }
            warned[path] = DateTime.Now.AddMinutes(2);
            sw.SendMsgToUser2("SolidSync: " + err + "\n\nThis file stays read-only, so your changes to it can't be saved.",
                (int)swMessageBoxIcon_e.swMbWarning, (int)swMessageBoxBtn_e.swMbOk);
            return false;
        }

        internal void LockFromPane(string rel)
        {
            Safe(() =>
            {
                if (Engine == null) return;
                var full = Engine.FullPath(rel);
                TakeLock(FindOpen(rel), full);
            });
        }

        // Project files currently open in SOLIDWORKS (project-relative paths), and the one being worked on: the active
        // document, or the part being edited in place inside an active assembly.
        internal List<string> OpenFiles(out string active)
        {
            active = null;
            var list = new List<string>();
            try
            {
                if (Engine == null || sw == null) return list;
                foreach (var d in ((object[])sw.GetDocuments() ?? new object[0]).Cast<ModelDoc2>())
                {
                    var r = Engine.Rel(d.GetPathName());
                    if (r != null) list.Add(r);
                }
                var a = sw.ActiveDoc as ModelDoc2;
                if (a != null)
                {
                    active = Engine.Rel(a.GetPathName());
                    var asm = a as AssemblyDoc;
                    var target = asm != null ? asm.GetEditTarget() as ModelDoc2 : null;
                    if (target != null && Engine.Rel(target.GetPathName()) != null) active = Engine.Rel(target.GetPathName());
                }
            }
            catch (Exception e) { Util.Log("open files: " + e.Message); }
            return list;
        }

        // Files an assembly/drawing references, read from the file without opening it (direct references only).
        internal List<string> Dependencies(string full)
        {
            var result = new List<string>();
            try
            {
                var arr = sw.GetDocumentDependencies2(full, false, true, false) as object[];
                if (arr != null)
                    for (var i = 1; i < arr.Length; i += 2) result.Add((string)arr[i]); // pairs: name, path
            }
            catch (Exception e) { Util.Log("dependencies of " + full + ": " + e.Message); }
            return result;
        }

        internal void OpenFromPane(string rel)
        {
            Safe(() =>
            {
                if (Engine == null) return;
                var full = Engine.FullPath(rel);
                var ext = Path.GetExtension(full).ToLowerInvariant();
                var type = ext == ".sldprt" ? swDocumentTypes_e.swDocPART : ext == ".sldasm" ? swDocumentTypes_e.swDocASSEMBLY
                    : ext == ".slddrw" ? swDocumentTypes_e.swDocDRAWING : swDocumentTypes_e.swDocNONE;
                if (type == swDocumentTypes_e.swDocNONE) { Ui.Notice(Path.GetFileName(rel) + " isn't a SOLIDWORKS file."); return; }
                int errors = 0, warnings = 0;
                sw.OpenDoc6(full, (int)type, (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref errors, ref warnings);
                if (errors != 0) Ui.Notice("Couldn't open " + Path.GetFileName(rel) + " (error " + errors + ")");
            });
        }

        internal void ReleaseFromPane(string rel)
        {
            Safe(() =>
            {
                if (Engine == null) return;
                var full = Engine.FullPath(rel);
                var doc = FindOpen(rel);
                if (doc != null && doc.GetSaveFlag())
                {
                    MessageBox.Show(Ui, "Save " + Path.GetFileName(rel) + " first (or close it without saving), then release.", "SolidSync");
                    return;
                }
                if (doc != null && !doc.IsOpenedReadOnly()) doc.SetReadOnlyState(true);
                Engine.ReleaseWhenSynced(full);
            });
        }

        // The open document for a project file, matched on its project-relative path (case and slashes ignored).
        ModelDoc2 FindOpen(string rel)
        {
            var docs = ((object[])sw.GetDocuments() ?? new object[0]).Cast<ModelDoc2>().ToList();
            var doc = docs.FirstOrDefault(d => string.Equals(Engine.Rel(d.GetPathName()), rel, StringComparison.OrdinalIgnoreCase));
            if (doc == null)
                Util.Log("no open document for " + rel + "; open: " + string.Join(" | ", docs.Select(d => d.GetPathName() + (d.IsOpenedReadOnly() ? " (ro)" : ""))));
            return doc;
        }

        // A teammate's newer version was written to disk: show it.
        void Reload(string full, int oldVersion, int newVersion, string author)
        {
            Safe(() =>
            {
                var doc = sw.GetOpenDocumentByName(full) as ModelDoc2;
                if (doc == null) return;
                // Count mate errors in the other open assemblies before and after, to spot a change that broke mates.
                var asms = ((object[])sw.GetDocuments() ?? new object[0]).Cast<ModelDoc2>()
                    .Where(d => d.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY && !SameFile(d, doc)).ToList();
                var before = asms.ToDictionary(a => a, CountMateErrors);
                if (doc.GetSaveFlag())
                {
                    Ui.Notice(Path.GetFileName(full) + " was updated by a teammate. Close it without saving to see their version.");
                    return;
                }
                var h = hooks.FirstOrDefault(x => x.Doc == doc);
                if (h != null) h.QuietUntil = DateTime.Now.AddSeconds(5);
                var result = doc.ReloadOrReplace(true, full, true);
                Util.Log("reload " + full + " -> " + result);
                var active = sw.ActiveDoc as ModelDoc2;
                if (active != null) active.GraphicsRedraw2(); // no rebuild: it would mark the doc modified and block the next reload

                var broken = new List<string>();
                foreach (var a in asms)
                {
                    a.EditRebuild3(); // mates only re-evaluate on rebuild; the assembly is already modified by the reload
                    var added = CountMateErrors(a) - before[a];
                    if (added > 0) broken.Add(added + " mate" + (added == 1 ? "" : "s") + " in " + Path.GetFileName(a.GetPathName()));
                }
                if (broken.Count == 0 || oldVersion <= 0 || Engine == null) return;
                var rel = Engine.Rel(full);
                prompting = true;
                try
                {
                    var answer = sw.SendMsgToUser2("SolidSync: " + (author ?? "A teammate") + "'s new version of " + Path.GetFileName(full)
                        + " (v" + newVersion + ") broke " + string.Join(", ", broken) + ".\n\n"
                        + "Yes = restore v" + oldVersion + " for everyone.\nNo = keep the new version and fix the mates.",
                        (int)swMessageBoxIcon_e.swMbWarning, (int)swMessageBoxBtn_e.swMbYesNo);
                    if (answer != (int)swMessageBoxResult_e.swMbHitYes) return;
                    var err = Engine.Restore(rel, oldVersion);
                    if (err != null) sw.SendMsgToUser2("SolidSync: " + err, (int)swMessageBoxIcon_e.swMbWarning, (int)swMessageBoxBtn_e.swMbOk);
                }
                finally { prompting = false; }
            });
        }

        static int CountMateErrors(ModelDoc2 asm)
        {
            var n = 0;
            for (var f = asm.FirstFeature() as Feature; f != null; f = f.GetNextFeature() as Feature)
            {
                if (f.GetTypeName2() != "MateGroup") continue;
                for (var m = f.GetFirstSubFeature() as Feature; m != null; m = m.GetNextSubFeature() as Feature)
                {
                    bool isWarning;
                    if (m.GetErrorCode2(out isWarning) != 0 && !isWarning) n++;
                }
            }
            return n;
        }

        // Only edits the user is making count: the active document, or the part being edited inside an assembly.
        bool IsUserEditing(ModelDoc2 doc)
        {
            var active = sw.ActiveDoc as ModelDoc2;
            if (active == null) return false;
            if (SameFile(active, doc)) return true;
            if (active.GetType() == (int)swDocumentTypes_e.swDocASSEMBLY)
            {
                var target = ((AssemblyDoc)active).GetEditTarget() as ModelDoc2;
                return target != null && SameFile(target, doc);
            }
            return false;
        }

        static bool SameFile(ModelDoc2 a, ModelDoc2 b)
        {
            return string.Equals(a.GetPathName(), b.GetPathName(), StringComparison.OrdinalIgnoreCase);
        }

        static void Safe(Action a)
        {
            try { a(); } catch (Exception e) { Util.Log("handler: " + e); } // never let an exception reach SOLIDWORKS
        }

        static string IconPath()
        {
            var path = Path.Combine(Util.AppDir, "icon.bmp");
            try
            {
                Directory.CreateDirectory(Util.AppDir);
                if (!File.Exists(path))
                    using (var bmp = new Bitmap(16, 18))
                    using (var g = Graphics.FromImage(bmp))
                    using (var f = new Font("Segoe UI", 9f, FontStyle.Bold))
                    {
                        g.Clear(Color.FromArgb(0, 122, 204));
                        g.DrawString("S", f, Brushes.White, 2, 1);
                        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Bmp);
                    }
            }
            catch (Exception e) { Util.Log("icon: " + e.Message); }
            return path;
        }

        // ---------------- COM registration (regasm /codebase)

        const string AddinKey = @"SOFTWARE\SolidWorks\Addins\{6F1E2C3A-9B7D-4E51-A0C2-5D8B1F3E7A91}";
        const string StartupKey = @"Software\SolidWorks\AddInsStartup\{6F1E2C3A-9B7D-4E51-A0C2-5D8B1F3E7A91}";

        [ComRegisterFunction]
        public static void Register(Type t)
        {
            using (var k = Registry.LocalMachine.CreateSubKey(AddinKey))
            {
                k.SetValue(null, 0);
                k.SetValue("Title", "SolidSync");
                k.SetValue("Description", "Cloud sync, edit locks and live reload for small teams");
            }
            using (var k = Registry.CurrentUser.CreateSubKey(StartupKey)) k.SetValue(null, 1, RegistryValueKind.DWord);
        }

        [ComUnregisterFunction]
        public static void Unregister(Type t)
        {
            Registry.LocalMachine.DeleteSubKey(AddinKey, false);
            Registry.CurrentUser.DeleteSubKey(StartupKey, false);
        }
    }

    // Per-document SOLIDWORKS event subscriptions (part, assembly or drawing).
    class DocHook
    {
        public readonly ModelDoc2 Doc;
        public string Path;
        public DateTime QuietUntil = DateTime.Now.AddSeconds(3); // ignore rebuild "modifications" while loading
        public DateTime? DirtySince; // first autosave tick that saw unsaved changes
        readonly SwAddin owner;
        readonly PartDoc part;
        readonly AssemblyDoc asm;
        readonly DrawingDoc drw;

        public DocHook(SwAddin owner, ModelDoc2 doc)
        {
            this.owner = owner;
            Doc = doc;
            Path = doc.GetPathName();
            part = doc as PartDoc;
            asm = doc as AssemblyDoc;
            drw = doc as DrawingDoc;
            if (part != null) { part.FileSavePostNotify += Saved; part.ModifyNotify += Modified; part.DestroyNotify2 += Destroyed; }
            if (asm != null) { asm.FileSavePostNotify += Saved; asm.ModifyNotify += Modified; asm.DestroyNotify2 += Destroyed; }
            if (drw != null) { drw.FileSavePostNotify += Saved; drw.ModifyNotify += Modified; drw.DestroyNotify2 += Destroyed; }
        }

        public void Unhook()
        {
            if (part != null) { part.FileSavePostNotify -= Saved; part.ModifyNotify -= Modified; part.DestroyNotify2 -= Destroyed; }
            if (asm != null) { asm.FileSavePostNotify -= Saved; asm.ModifyNotify -= Modified; asm.DestroyNotify2 -= Destroyed; }
            if (drw != null) { drw.FileSavePostNotify -= Saved; drw.ModifyNotify -= Modified; drw.DestroyNotify2 -= Destroyed; }
        }

        int Saved(int saveType, string fileName) { owner.OnSaved(this, fileName); return 0; }
        int Modified() { owner.OnModified(this); return 0; }
        int Destroyed(int destroyType) { owner.OnDestroyed(this); return 0; }
    }
}
