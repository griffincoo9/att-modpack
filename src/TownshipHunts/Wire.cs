using System;
using System.Collections;
using System.Globalization;
using System.Reflection;
using Alta.Networking;
using Alta.Serialization;
using UnityEngine;

namespace TownshipHunts
{
    // Own message number (Emberwyrm 141, Armory 143, Hearthscreen 88).
    public static class Wire
    {
        public const int WireType = 147;
        public const uint Ver = 1;

        // client -> server
        public const uint KHello = 1, KTake = 10, KGiveUp = 11, KCarve = 12, KBeastHit = 14, KForm = 15, KStrike = 17, KBurst = 18;
        // server -> client
        public const uint KBoard = 2, KState = 3, KTarget = 4, KCarcass = 5, KCarcassGone = 6, KSay = 7, KBeast = 8, KBeastAct = 9, KBeastGone = 13, KFormOut = 16, KBurstFx = 19;
        public const uint KBow = 20;

        static ConnectionChannel channel;

        public static void Codec(Alta.Serialization.Stream s, ref uint ver, ref uint kind, ref string body)
        {
            s.SerializeBits(ref ver, 8);
            s.SerializeBits(ref kind, 8);
            s.SerializeString(ref body, (Alta.Serialization.Stream.StringEncoding)1);
        }

        public static bool Send(Connection c, uint kind, string body)
        {
            var ch = Channel();
            if (c == null || ch == null) return false;
            uint v = Ver, k = kind; string b = body ?? "";
            try { return c.Send(ch, (MessageType)WireType, (Connection x, Alta.Serialization.Stream s) => Codec(s, ref v, ref k, ref b)); }
            catch (Exception ex) { Main.Log.Warning("Township Hunts send failed: " + ex.Message); return false; }
        }

        public static ConnectionChannel Channel()
        {
            if (channel != null) return channel;
            Type g = FindType("GlobalSettings`1"), n = FindType("NetworkingSettings");
            if (g == null || n == null) return null;
            object inst = Get(g.MakeGenericType(n), null, "Instance", BindingFlags.Static);
            var list = inst != null ? Get(inst.GetType(), inst, "Channels", BindingFlags.Instance) as IEnumerable : null;
            if (list == null) return null;
            float best = float.MaxValue;
            foreach (var o in list)
            {
                var c = o as ConnectionChannel;
                if (c != null && c.IsReliable && c.MaximumSendInterval < best) { best = c.MaximumSendInterval; channel = c; }
            }
            return channel;
        }

        static object Get(Type t, object target, string name, BindingFlags kind)
        {
            var f = kind | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.FlattenHierarchy;
            for (var x = t; x != null; x = x.BaseType)
            {
                var p = x.GetProperty(name, f);
                if (p != null && p.GetIndexParameters().Length == 0) return p.GetValue(target, null);
                var fi = x.GetField(name, f) ?? x.GetField(char.ToLowerInvariant(name[0]) + name.Substring(1), f);
                if (fi != null) return fi.GetValue(target);
            }
            return null;
        }

        public static Type FindType(string name)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); } catch (ReflectionTypeLoadException ex) { types = ex.Types; } catch { continue; }
                if (types == null) continue;
                foreach (var t in types) if (t != null && t.Name == name) return t;
            }
            return null;
        }

        public static Type FindType(string asmName, string fullName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                if (asm.GetName().Name != asmName) continue;
                try { return asm.GetType(fullName); } catch { return null; }
            }
            return null;
        }

        public static string F(float v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }
        public static string V(Vector3 v) { return F(v.x) + "," + F(v.y) + "," + F(v.z); }

        public static bool Floats(string[] parts, int start, int n, out float[] r)
        {
            r = null;
            if (parts == null || parts.Length < start + n) return false;
            var a = new float[n];
            for (int i = 0; i < n; i++)
            {
                float f;
                if (!float.TryParse(parts[start + i], NumberStyles.Float, CultureInfo.InvariantCulture, out f)) return false;
                if (float.IsNaN(f) || float.IsInfinity(f) || Math.Abs(f) > 100000f) return false;
                a[i] = f;
            }
            r = a; return true;
        }

        // Text fields in the '|' separated messages
        public static string Clean(string s) { return (s ?? "").Replace("|", "/").Replace(";", ",").Replace("\n", " "); }
    }
}
