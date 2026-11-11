using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace SolidSync
{
    // Plain-English description of what changed between two saves, from their feature lists.
    // A feature list is captured when the file is saved: {"f":[{"n":"Boss-Extrude1","t":"Extrusion","d":{"D1|mm":87.5}}]}
    // (feature name, type, and its dimensions with units). It's stored encrypted in encrypted projects.
    public static class Summary
    {
        // Returns "" when either side has no details.
        public static string Diff(string prevJson, string curJson)
        {
            var prev = Parse(prevJson);
            var cur = Parse(curJson);
            if (prev == null || cur == null) return "";
            var added = cur.Keys.Where(k => !prev.ContainsKey(k)).ToList();
            var removed = prev.Keys.Where(k => !cur.ContainsKey(k)).ToList();
            var changed = new List<string>();
            foreach (var name in cur.Keys.Where(prev.ContainsKey))
                foreach (var dim in cur[name])
                {
                    double old;
                    if (prev[name].TryGetValue(dim.Key, out old) && Math.Abs(old - dim.Value) > 0.0005)
                    {
                        var parts = dim.Key.Split('|');
                        var unit = parts.Length > 1 ? " " + parts[1] : "";
                        changed.Add(name + ": " + parts[0] + " " + Num(old) + " → " + Num(dim.Value) + unit);
                    }
                }
            var text = new List<string>();
            if (added.Count > 0) text.Add("Added " + Few(added));
            if (removed.Count > 0) text.Add("Removed " + Few(removed));
            if (changed.Count > 0) text.Add(string.Join(", ", changed.Take(2)) + (changed.Count > 2 ? " +" + (changed.Count - 2) + " more" : ""));
            return text.Count == 0 ? "No feature changes" : string.Join("; ", text);
        }

        static string Few(List<string> names)
        {
            return string.Join(", ", names.Take(3)) + (names.Count > 3 ? " +" + (names.Count - 3) + " more" : "");
        }

        static string Num(double v) { return Math.Round(v, 2).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture); }

        // feature name -> (dimension key -> value)
        static Dictionary<string, Dictionary<string, double>> Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return null;
            try
            {
                var root = Util.Json.Deserialize<Dictionary<string, object>>(json);
                var result = new Dictionary<string, Dictionary<string, double>>();
                foreach (Dictionary<string, object> f in (IEnumerable)root["f"])
                {
                    var dims = new Dictionary<string, double>();
                    if (f.ContainsKey("d") && f["d"] is Dictionary<string, object>)
                        foreach (var kv in (Dictionary<string, object>)f["d"]) dims[kv.Key] = Convert.ToDouble(kv.Value);
                    result[(string)f["n"]] = dims;
                }
                return result;
            }
            catch (Exception) { return null; }
        }
    }
}
