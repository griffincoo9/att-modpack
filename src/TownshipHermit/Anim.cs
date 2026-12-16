// Plays a custom model's own animations: picks one for what the Hermit is doing and blends between them.
// Clip names can be set in MelonPreferences (AnimIdle, AnimWalk, ...); left empty, a clip is picked by its name.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace TownshipHermit
{
    public sealed class NodeTag : MonoBehaviour { public int Index; }

    public static class Anim
    {
        public sealed class Channel { public int Node, Path; public float[] Times, Values; public bool Step; } // Path: 0 move, 1 turn, 2 scale
        public sealed class Clip { public string Name; public float Length; public readonly List<Channel> Channels = new List<Channel>(); }

        public enum Act { Idle, Walk, Run, Search, Chase, Catch, Stunned, Chore }
        static readonly string[][] words =
        {
            new[] { "idle", "stand", "breath", "wait", "rest" },
            new[] { "walk", "move", "stroll" },
            new[] { "run", "sprint", "jog" },
            new[] { "search", "look", "inspect", "sniff", "suspic" },
            new[] { "chase", "run", "sprint", "angry" },
            new[] { "catch", "grab", "attack", "caught", "jumpscare", "lunge" },
            new[] { "stun", "dizzy", "hit", "fall", "knock", "daze" },
            new[] { "chore", "work", "sweep", "fix", "tinker", "read", "idle" },
        };

        static Clip[] chosen; static bool picked;

        static MelonLoader.MelonPreferences_Entry<string> Setting(Act a)
        {
            switch (a)
            {
                case Act.Idle: return Config.AnimIdle; case Act.Walk: return Config.AnimWalk; case Act.Run: return Config.AnimRun;
                case Act.Search: return Config.AnimSearch; case Act.Chase: return Config.AnimChase; case Act.Catch: return Config.AnimCatch;
                case Act.Stunned: return Config.AnimStunned; default: return Config.AnimChore;
            }
        }

        static void Pick(List<Clip> clips)
        {
            picked = true;
            int n = Enum.GetValues(typeof(Act)).Length;
            chosen = new Clip[n];
            for (int a = 0; a < n; a++)
            {
                string want = (Setting((Act)a).Value ?? "").Trim();
                if (want.Length > 0) chosen[a] = clips.Find(c => string.Equals(c.Name, want, StringComparison.OrdinalIgnoreCase)) ?? clips.Find(c => c.Name.IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0);
                if (chosen[a] == null) foreach (var w in words[a]) { chosen[a] = clips.Find(c => c.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0); if (chosen[a] != null) break; }
            }
            // fall back: idle → first clip; run → walk; chase → run; search, chore, stunned → idle
            if (chosen[(int)Act.Idle] == null) chosen[(int)Act.Idle] = clips[0];
            if (chosen[(int)Act.Walk] == null) chosen[(int)Act.Walk] = chosen[(int)Act.Idle];
            if (chosen[(int)Act.Run] == null) chosen[(int)Act.Run] = chosen[(int)Act.Walk];
            if (chosen[(int)Act.Chase] == null) chosen[(int)Act.Chase] = chosen[(int)Act.Run];
            foreach (var a in new[] { Act.Search, Act.Chore, Act.Stunned, Act.Catch }) if (chosen[(int)a] == null) chosen[(int)a] = chosen[(int)Act.Idle];
            var sb = new System.Text.StringBuilder("Township Hermit animations:");
            for (int a = 0; a < n; a++) sb.Append(' ').Append((Act)a).Append('=').Append(chosen[a].Name).Append(';');
            Main.Log.Msg(sb.ToString());
        }

        public sealed class Player
        {
            readonly Dictionary<int, Transform> nodes = new Dictionary<int, Transform>();
            readonly Dictionary<int, Vector3> restPos = new Dictionary<int, Vector3>();
            readonly Dictionary<int, Quaternion> restRot = new Dictionary<int, Quaternion>();
            readonly Dictionary<int, Vector3> restScale = new Dictionary<int, Vector3>();
            Clip cur, prev; float curT, prevT, fade = 1f; Act act = (Act)(-1);

            public Player(GameObject model, List<Clip> clips)
            {
                if (!picked) Pick(clips);
                foreach (var t in model.GetComponentsInChildren<NodeTag>(true))
                {
                    nodes[t.Index] = t.transform;
                    restPos[t.Index] = t.transform.localPosition; restRot[t.Index] = t.transform.localRotation; restScale[t.Index] = t.transform.localScale;
                }
            }

            public void Play(Act a, float speed, float dt)
            {
                var c = chosen[(int)a];
                if (a != act)
                {
                    act = a;
                    if (c != cur) { prev = cur; prevT = curT; cur = c; curT = 0f; fade = prev == null ? 1f : 0f; }
                }
                curT += dt * speed; prevT += dt;
                fade = Mathf.MoveTowards(fade, 1f, dt / 0.25f);
                bool once = a == Act.Catch || a == Act.Stunned && cur != null && cur.Name.IndexOf("fall", StringComparison.OrdinalIgnoreCase) >= 0;
                Apply(prev, prevT, false, 1f);
                Apply(cur, curT, once, fade);
            }

            void Apply(Clip c, float t, bool once, float w)
            {
                if (c == null || w <= 0f) return;
                float len = Mathf.Max(c.Length, 0.0001f);
                t = once ? Mathf.Min(t, len) : t % len;
                foreach (var ch in c.Channels)
                {
                    Transform tr; if (!nodes.TryGetValue(ch.Node, out tr) || tr == null) continue;
                    int k = 0, n = ch.Times.Length; if (n == 0) continue;
                    while (k + 1 < n && ch.Times[k + 1] <= t) k++;
                    float f = 0f;
                    if (!ch.Step && k + 1 < n && t > ch.Times[k]) f = (t - ch.Times[k]) / Mathf.Max(ch.Times[k + 1] - ch.Times[k], 1e-5f);
                    int k2 = Mathf.Min(k + 1, n - 1);
                    if (ch.Path == 1)
                    {
                        var a = new Quaternion(ch.Values[k * 4], ch.Values[k * 4 + 1], ch.Values[k * 4 + 2], ch.Values[k * 4 + 3]);
                        var b = new Quaternion(ch.Values[k2 * 4], ch.Values[k2 * 4 + 1], ch.Values[k2 * 4 + 2], ch.Values[k2 * 4 + 3]);
                        var q = Quaternion.Slerp(Norm(a), Norm(b), f);
                        tr.localRotation = w >= 1f ? q : Quaternion.Slerp(tr.localRotation, q, w);
                    }
                    else
                    {
                        var a = new Vector3(ch.Values[k * 3], ch.Values[k * 3 + 1], ch.Values[k * 3 + 2]);
                        var b = new Vector3(ch.Values[k2 * 3], ch.Values[k2 * 3 + 1], ch.Values[k2 * 3 + 2]);
                        var v = Vector3.Lerp(a, b, f);
                        if (ch.Path == 0) tr.localPosition = w >= 1f ? v : Vector3.Lerp(tr.localPosition, v, w);
                        else tr.localScale = w >= 1f ? v : Vector3.Lerp(tr.localScale, v, w);
                    }
                }
            }

            static Quaternion Norm(Quaternion q)
            {
                float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
                return m < 1e-6f ? Quaternion.identity : new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m);
            }
        }
    }
}
