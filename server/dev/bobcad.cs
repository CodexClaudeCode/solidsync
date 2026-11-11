// "Bob's hands": real CAD edits on a part file through the running SOLIDWORKS (typed API, so it works from any shell).
//   bobcad inspect <file>                                  list features; holes/cuts show their sketch circle centre
//   bobcad replace <file> <feature> <dx_mm> <dy_mm> <d_mm>  new through-all hole on the same face/plane as <feature>,
//                                                          centred dx,dy from it, then delete <feature>
//   bobcad hole <file> <feature> <dx_mm> <dy_mm> <d_mm>     same, but keep <feature>
// Only ever pass a COPY of a project file.
using System;
using System.Runtime.InteropServices;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;

static class BobCad
{
    static int Main(string[] a)
    {
        if (a.Length < 2) { Console.WriteLine("usage: inspect|replace|hole <file> ..."); return 1; }
        var sw = (SldWorks)Marshal.GetActiveObject("SldWorks.Application");
        int e = 0, w = 0;
        var doc = (ModelDoc2)sw.OpenDoc6(a[1], (int)swDocumentTypes_e.swDocPART, (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref e, ref w);
        if (doc == null) { Console.WriteLine("couldn't open " + a[1] + " (error " + e + ")"); return 2; }
        try
        {
            if (a[0] == "inspect") { Inspect(doc); return 0; }
            var name = a[2];
            var dx = double.Parse(a[3]) / 1000; var dy = double.Parse(a[4]) / 1000; var r = double.Parse(a[5]) / 2000;
            var old = FindFeature(doc, name);
            if (old == null) { Console.WriteLine("feature not found: " + name); return 3; }
            object refEnt; double cx, cy;
            if (!SketchInfo(old, out refEnt, out cx, out cy)) { Console.WriteLine("couldn't read the sketch of " + name); return 4; }

            // Try the offset in four directions and a few cut directions; a circle off the part or a cut into air fails.
            Feature cut = null;
            var offsets = new[] { new[] { dx, dy }, new[] { dy, dx }, new[] { -dx, -dy }, new[] { -dy, -dx } };
            var modes = new[] { new[] { false, false }, new[] { true, false }, new[] { true, true } }; // {singleDirection, flip}
            foreach (var o in offsets)
            {
                foreach (var m in modes)
                {
                    doc.ClearSelection2(true);
                    if (!SelectEntity(doc, refEnt)) { Console.WriteLine("couldn't select the face/plane " + name + " was sketched on"); return 5; }
                    doc.SketchManager.InsertSketch(true);
                    doc.SketchManager.CreateCircleByRadius(cx + o[0], cy + o[1], 0, r);
                    doc.SketchManager.InsertSketch(true);
                    cut = (Feature)doc.FeatureManager.FeatureCut4(m[0], m[1], false, (int)swEndConditions_e.swEndCondThroughAll, (int)swEndConditions_e.swEndCondThroughAll,
                        0.01, 0.01, false, false, false, false, 0, 0, false, false, false, false, false, true, true, true, true, false,
                        (int)swStartConditions_e.swStartSketchPlane, 0, false, false);
                    if (cut != null) { dx = o[0]; dy = o[1]; break; }
                    var leftover = (Feature)doc.FeatureByPositionReverse(0);   // remove the unused sketch before the next try
                    if (leftover != null && leftover.GetTypeName2() == "ProfileFeature")
                    {
                        doc.ClearSelection2(true);
                        leftover.Select2(false, 0);
                        doc.Extension.DeleteSelection2(0);
                    }
                }
                if (cut != null) break;
            }
            if (cut == null) { Console.WriteLine("hole cut failed in every direction: try a smaller offset"); return 6; }
            cut.Name = "Bob hole " + DateTime.Now.ToString("HHmmss");
            bool warn;
            var err = cut.GetErrorCode2(out warn);
            Console.WriteLine("added '" + cut.Name + "' " + (dx * 1000) + "," + (dy * 1000) + " mm from " + name + ", diameter " + (r * 2000) + " mm" + (err != 0 ? " (error " + err + ")" : ""));

            if (a[0] == "replace")
            {
                doc.ClearSelection2(true);
                old.Select2(false, 0);
                doc.Extension.DeleteSelection2((int)swDeleteSelectionOptions_e.swDelete_Absorbed);
                Console.WriteLine("deleted " + name);
            }
            doc.ForceRebuild3(false);
            doc.Save3((int)swSaveAsOptions_e.swSaveAsOptions_Silent, ref e, ref w);
            Console.WriteLine("saved (error " + e + ")");
            return 0;
        }
        finally { sw.CloseDoc(doc.GetTitle()); }
    }

    static Feature FindFeature(ModelDoc2 doc, string name)
    {
        for (var f = (Feature)doc.FirstFeature(); f != null; f = (Feature)f.GetNextFeature())
            if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f;
        return null;
    }

    // The feature's sketch: what it's drawn on, and the centre of its first circle (or first point, for Hole Wizard).
    static bool SketchInfo(Feature f, out object refEnt, out double cx, out double cy)
    {
        refEnt = null; cx = cy = 0;
        for (var sub = (Feature)f.GetFirstSubFeature(); sub != null; sub = (Feature)sub.GetNextSubFeature())
        {
            var sk = sub.GetSpecificFeature2() as Sketch;
            if (sk == null) continue;
            int type = 0;
            refEnt = sk.GetReferenceEntity(ref type);
            var segs = sk.GetSketchSegments() as object[];
            if (segs != null)
                foreach (SketchSegment s in segs)
                {
                    var arc = s as SketchArc;
                    if (arc == null) continue;
                    var c = (SketchPoint)arc.GetCenterPoint2();
                    cx = c.X; cy = c.Y;
                    return refEnt != null;
                }
            var pts = sk.GetSketchPoints2() as object[];
            if (pts != null && pts.Length > 0) { var p = (SketchPoint)pts[0]; cx = p.X; cy = p.Y; return refEnt != null; }
        }
        return false;
    }

    static bool SelectEntity(ModelDoc2 doc, object ent)
    {
        var en = ent as Entity;
        if (en != null && en.Select4(false, null)) return true;
        var feat = ent as Feature;
        if (feat != null && feat.Select2(false, 0)) return true;
        return false;
    }

    static void Inspect(ModelDoc2 doc)
    {
        for (var f = (Feature)doc.FirstFeature(); f != null; f = (Feature)f.GetNextFeature())
        {
            var t = f.GetTypeName2();
            if (t.IndexOf("Folder", StringComparison.Ordinal) >= 0 || t == "RefPlane" || t == "OriginProfileFeature" || t == "MaterialFolder") continue;
            object ent; double cx, cy;
            var info = SketchInfo(f, out ent, out cx, out cy) ? string.Format("  centre {0:0.#},{1:0.#} mm on {2}", cx * 1000, cy * 1000, ent is Face2 ? "a face" : "a plane") : "";
            Console.WriteLine("{0,-26} {1,-14}{2}", f.Name, t, info);
        }
    }
}
