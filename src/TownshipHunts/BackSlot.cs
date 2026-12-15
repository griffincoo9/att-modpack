// Lets the Hingeblade go on your back: finds the docks on a player's back and shoulders and gives the
// Hingeblade the tags those docks accept. Runs on both halves, because the server checks docking too.
using System.Collections.Generic;
using System.Text;
using Alta.Inventory;
using UnityEngine;

namespace TownshipHunts
{
    public static class BackSlot
    {
        static bool done, logged;
        static float next;
        public static string Found = "";

        public static void Tick()
        {
            if (done || Time.realtimeSinceStartup < next) return;
            next = Time.realtimeSinceStartup + 3f;
            var items = new List<Item>();
            foreach (var w in WeaponArt.All)
            {
                if (w.Prefab == null) return;   // wait until both weapons exist
                var pk = w.Prefab.GetComponent<Pickup>() ?? w.Prefab.GetComponentInChildren<Pickup>(true);
                if (pk == null || pk.Item == null) return;
                items.Add(pk.Item);
            }

            var docks = Object.FindObjectsOfType<PickupDock>();
            var all = new StringBuilder(); var picked = new List<PickupTag>(); var names = new StringBuilder();
            foreach (var d in docks)
            {
                if (d == null || d.PlayerController == null || d.Settings == null) continue;
                string path = Path(d.transform, 4);
                all.Append(path).Append(" [").Append(Tags(d.Settings.IncludedTags)).Append("]  ");
                string low = path.ToLowerInvariant();
                if (!(low.Contains("back") || low.Contains("shoulder") || low.Contains("spine"))) continue;
                foreach (var t in d.Settings.IncludedTags)
                    if (t != null && !picked.Contains(t)) picked.Add(t);
                names.Append(path).Append("; ");
            }
            if (docks.Length > 0 && !logged && all.Length > 0) { logged = true; Main.Log.Msg("Player docks seen: " + all); }
            if (picked.Count == 0) return;   // no player in the world yet, or no back dock found; try again
            foreach (var item in items) foreach (var t in picked) if (!item.Tags.Contains(t)) item.Tags.Add(t);
            done = true; Found = Tags(picked);
            Main.Log.Msg("Hingeblade and Twinedge can go on your back now (docks: " + names + " tags: " + Found + ")");
        }

        static string Path(Transform t, int depth)
        {
            var parts = new List<string>();
            for (int i = 0; i < depth && t != null; i++, t = t.parent) parts.Insert(0, t.name);
            return string.Join("/", parts.ToArray());
        }

        static string Tags(List<PickupTag> list)
        {
            var sb = new StringBuilder();
            foreach (var t in list) if (t != null) sb.Append(sb.Length > 0 ? ", " : "").Append(t.name);
            return sb.ToString();
        }
    }
}
