using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace SolidSync
{
    // File thumbnails from Windows (the same preview Explorer shows, drawn by SOLIDWORKS' shell extension), made on a
    // background thread and cached by path + last-write time. Used by TaskPane.DrawFile; returns null until ready.
    class Thumbs
    {
        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(Size size, int flags, out IntPtr bitmap); }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr bindCtx, [MarshalAs(UnmanagedType.LPStruct)] Guid iid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr h);

        const int ThumbnailOnly = 0x8; // no fallback to the generic file icon: the panel draws its own glyph then

        readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        readonly Queue<string> queue = new Queue<string>();
        readonly HashSet<string> queued = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        public Action Ready; // a thumbnail finished (background thread)

        public Thumbs()
        {
            var t = new Thread(Work) { IsBackground = true, Name = "SolidSync thumbnails" };
            t.SetApartmentState(ApartmentState.STA); // shell thumbnail handlers need STA
            t.Start();
        }

        public Bitmap Get(string full)
        {
            if (!File.Exists(full)) return null;
            var key = full + "|" + File.GetLastWriteTimeUtc(full).Ticks;
            lock (cache)
            {
                Bitmap b;
                if (cache.TryGetValue(key, out b)) return b;
                if (queued.Add(key)) { queue.Enqueue(key); wake.Set(); }
            }
            return null;
        }

        void Work()
        {
            while (true)
            {
                string key;
                lock (cache) key = queue.Count > 0 ? queue.Dequeue() : null;
                if (key == null) { wake.WaitOne(); continue; }
                Bitmap bmp = null;
                try
                {
                    IShellItemImageFactory f;
                    SHCreateItemFromParsingName(key.Substring(0, key.LastIndexOf('|')), IntPtr.Zero, typeof(IShellItemImageFactory).GUID, out f);
                    IntPtr h;
                    if (f.GetImage(new Size(64, 64), ThumbnailOnly, out h) == 0 && h != IntPtr.Zero)
                    {
                        bmp = Image.FromHbitmap(h);
                        DeleteObject(h);
                    }
                    Marshal.ReleaseComObject(f);
                }
                catch (Exception e) { Util.Log("thumbnail: " + e.Message); }
                lock (cache) cache[key] = bmp; // null too, so a file without a thumbnail isn't retried until it changes
                var r = Ready;
                if (bmp != null && r != null) r();
            }
        }
    }
}
