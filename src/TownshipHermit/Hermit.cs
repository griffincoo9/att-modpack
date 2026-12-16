// The Hermit's mind, run on the server. Ported in spirit from NeighborLab's NeighborAI (Bonelab): chores → spot →
// chase → search where he last saw you → back to chores, with noises that draw him, stuns from hard hits, and a
// grab that throws you out of his house. ATT has no navmesh, so he walks a graph of spots set in his house.
using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace TownshipHermit
{
    public enum Mode { Chore = 0, Walk = 1, Look = 2, Investigate = 3, Hunt = 4, Chase = 5, Catch = 6, Stunned = 7, Startled = 8, Away = 9 }
    public enum ChoreKind { Sweep = 0, Tinker = 1, Window = 2, Read = 3, Warm = 4 }

    public sealed class Spot
    {
        public Vector3 Pos; public float Yaw; public int Kind = -1;   // Kind < 0: a search spot, not a chore
        public float Worry;          // grows where players are seen or caught; he checks there more
        public bool Searched;
        public readonly List<int> Links = new List<int>();
    }

    public static class Brain
    {
        sealed class Seen { public PlayerController Pc; public string Name; public Vector3 Head, Feet, LastHead; public float Moving; }

        // ---- state (read by ServerHalf to send to players) ----
        public static bool Present;
        public static Vector3 Pos; public static float Yaw, Speed, Look;
        public static Mode M; public static int Chore = -1; static float modeAt, modeUntil;
        public static string TargetName = "";
        static PlayerController target; static Vector3 lastSeenPos; static float lastSeenAt;
        static Vector3 goal; static readonly List<Vector3> path = new List<Vector3>(); static float nextPlan, nextSkip;
        static float huntUntil, stunImmuneUntil, nextSense, nextNoiseScan, stuckCheckAt; static Vector3 stuckFrom; static int stuckTries;
        static int lastChore = -1, searchSpot = -1;
        static Vector3 noiseAt; static bool sleeping;
        static readonly Dictionary<string, float> grace = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
        static readonly Dictionary<string, Seen> seen = new Dictionary<string, Seen>(StringComparer.OrdinalIgnoreCase);
        static readonly List<Seen> players = new List<Seen>();
        static readonly Random rng = new Random();
        static Door openedDoor; static float doorCloseAt;

        // ---- the house ----
        public static Vector3 Home;
        public static readonly List<Spot> Spots = new List<Spot>();   // search spots and chore spots together
        static bool graphDirty = true; static float nextGraph;

        public static Action<string, string> Act;          // (what, detail) → sent to players
        public static Action<PlayerController, string> Caught;
        public static int Catches;

        static float Rand(float a, float b) { return a + (float)rng.NextDouble() * (b - a); }
        static void Enter(Mode m, float now, float secs) { M = m; modeAt = now; modeUntil = now + secs; }
        public static void GraphChanged() { graphDirty = true; }

        public static void Appear(Vector3 at, float now)
        {
            Present = true; Pos = at; Pos.y = Ground(at, at.y); Yaw = 0f; Speed = 0f; Look = 0f;
            target = null; TargetName = ""; path.Clear(); Chore = -1;
            Enter(Mode.Walk, now, 0f); graphDirty = true;
        }

        public static void Vanish() { Present = false; target = null; TargetName = ""; path.Clear(); }

        public static void Calm(float now) { target = null; TargetName = ""; path.Clear(); Chore = -1; Enter(Mode.Walk, now, 0f); }

        // ======================================================================
        public static void Tick(float now, float dt)
        {
            if (!Present) return;
            dt = Mathf.Min(dt, 0.1f);
            Gather(now, dt);
            // nobody near: he naps at his chore and costs nothing
            bool anyone = false;
            foreach (var s in players) if ((s.Feet - Pos).sqrMagnitude < 90f * 90f) { anyone = true; break; }
            if (!anyone) { if (!sleeping) { sleeping = true; target = null; TargetName = ""; } Speed = 0f; return; }
            if (sleeping) { sleeping = false; graphDirty = true; }
            if (graphDirty || now >= nextGraph) BuildGraph(now);
            KeepDoor(now);

            if (now >= nextSense) { nextSense = now + 0.15f; Sense(now); }
            if (now >= nextNoiseScan) { nextNoiseScan = now + 0.5f; Listen(now); }

            switch (M)
            {
                case Mode.Stunned:
                    Speed = 0f;
                    if (now >= modeUntil) { stunImmuneUntil = now + 6f; StartHunt(now, lastSeenPos, 35f); Act?.Invoke("angry", ""); }
                    return;
                case Mode.Catch:
                    Speed = 0f; FaceTo(target != null ? target.PlayerFeetPosition : Pos + Fwd(), dt, 400f);
                    if (now >= modeUntil) FinishCatch(now);
                    return;
                case Mode.Startled:
                    Speed = 0f; if (target != null) FaceTo(target.PlayerFeetPosition, dt, 500f);
                    if (now >= modeUntil) Enter(Mode.Chase, now, 0f);
                    return;
                case Mode.Chase: Chase(now, dt); return;
                case Mode.Hunt: Hunt(now, dt); return;
                case Mode.Investigate: Investigate(now, dt); return;
                case Mode.Look:
                    Speed = 0f; Look = Mathf.Sin((now - modeAt) * 1.6f) * 70f;
                    if (now >= modeUntil) { Look = 0f; if (huntUntil > now) NextSearch(now); else Enter(Mode.Walk, now, 0f); }
                    return;
                case Mode.Away:
                    if (MoveAlong(now, dt, Config.WalkSpeed.Value * 1.4f)) { Chore = -1; Enter(Mode.Walk, now, 0f); }
                    return;
                default: Chores(now, dt); return;
            }
        }

        // ---------- chores (NeighborLab: Tasks) ----------
        static void Chores(float now, float dt)
        {
            Look = Mathf.MoveTowards(Look, 0f, dt * 90f);
            if (M == Mode.Walk)
            {
                if (Chore < 0 || Chore >= Spots.Count) { Chore = PickChore(); if (Chore < 0) { Wander(now); return; } PlanTo(Spots[Chore].Pos, now); }
                if (MoveAlong(now, dt, Config.WalkSpeed.Value))
                {
                    var sp = Spots[Chore];
                    Enter(Mode.Chore, now, sp.Kind < 0 ? Rand(3f, 5f) : Rand(9f, 17f));
                    Act?.Invoke("chore", sp.Kind.ToString());
                }
                return;
            }
            // doing it
            Speed = 0f;
            if (Chore >= 0 && Chore < Spots.Count) Yaw = Mathf.MoveTowardsAngle(Yaw, Spots[Chore].Yaw, dt * 120f);
            if (now >= modeUntil) { lastChore = Chore; Chore = -1; Enter(Mode.Walk, now, 0f); }
        }

        static int PickChore()
        {
            float total = 0f; var w = new float[Spots.Count];
            for (int i = 0; i < Spots.Count; i++)
            {
                if (i == lastChore && Spots.Count > 1) continue;
                w[i] = (Spots[i].Kind >= 0 ? 3f : 0.6f) + Spots[i].Worry;
                total += w[i];
            }
            if (total <= 0f) return -1;
            float r = Rand(0f, total);
            for (int i = 0; i < w.Length; i++) { r -= w[i]; if (r <= 0f && w[i] > 0f) return i; }
            return -1;
        }

        static void Wander(float now)
        {
            // no spots set: potter about near home
            float a = Rand(0f, Mathf.PI * 2f), r = Rand(1f, 5f);
            Spots.Add(new Spot { Pos = Home + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r, Yaw = Rand(0f, 360f), Kind = (int)ChoreKind.Tinker });
            Spots[Spots.Count - 1].Pos.y = Ground(Spots[Spots.Count - 1].Pos, Home.y);
            graphDirty = true; Chore = Spots.Count - 1;
            PlanTo(Spots[Chore].Pos, now);
        }

        // ---------- senses (NeighborLab: FieldOfView) ----------
        static void Gather(float now, float dt)
        {
            players.Clear();
            foreach (var ip in Player.AllPlayers)
            {
                var p = ip as Player;
                if (p == null || p.PlayerController == null || p.PlayerController.Head == null) continue;
                string name = ServerHalf.PlayerName(p);
                Seen s;
                if (!seen.TryGetValue(name, out s)) seen[name] = s = new Seen { Name = name };
                s.Pc = p.PlayerController; s.Head = s.Pc.Head.position; s.Feet = s.Pc.PlayerFeetPosition;
                float v = (s.Head - s.LastHead).magnitude / Mathf.Max(dt, 0.001f);
                if (v > 40f) v = 0f; // a teleport, not running
                s.Moving = Mathf.Lerp(s.Moving, v, 0.2f); s.LastHead = s.Head;
                players.Add(s);
            }
        }

        static Vector3 Eyes() { return Pos + Vector3.up * 1.62f + Fwd() * 0.15f; }
        public static Vector3 Fwd() { float r = Yaw * Mathf.Deg2Rad; return new Vector3(Mathf.Sin(r), 0f, Mathf.Cos(r)); }
        static bool Alert() { return M == Mode.Hunt || M == Mode.Chase || M == Mode.Investigate || M == Mode.Look && huntUntil > modeAt; }
        static bool Alive(PlayerController pc) { try { return pc != null && pc.Health != null && pc.Health.Health > 0f; } catch { return false; } }

        static bool CanSee(Seen s, float now)
        {
            if (!Alive(s.Pc)) return false;
            float g; if (grace.TryGetValue(s.Name, out g) && now < g) return false;
            if ((s.Feet - Home).magnitude > Config.HouseRadius.Value + 6f) return false;
            var eye = Eyes(); var to = s.Head - eye; float d = to.magnitude;
            bool crouched = s.Head.y - s.Feet.y < 1.05f;
            float range = Config.SightRange.Value * (Alert() ? 1.25f : 1f) * (crouched ? 0.55f : 1f);
            if (M == Mode.Chore && Chore >= 0 && Chore < Spots.Count && (Spots[Chore].Kind == (int)ChoreKind.Read || Spots[Chore].Kind == (int)ChoreKind.Window)) range *= 0.6f; // busy
            if (d > range) return false;
            float fov = Alert() ? 180f : 110f;
            var look = Quaternion.Euler(0f, Look, 0f) * Fwd();
            bool close = d < 2.2f && !crouched;
            if (!close && Vector3.Angle(look, new Vector3(to.x, 0f, to.z)) > fov * 0.5f) return false;
            return Clear(eye, s.Head, s.Pc.transform.root, 0f);
        }

        static void Sense(float now)
        {
            if (M == Mode.Stunned || M == Mode.Catch) return;
            Seen best = null; float bd = float.MaxValue;
            foreach (var s in players)
            {
                if (!CanSee(s, now)) continue;
                float d = (s.Feet - Pos).sqrMagnitude;
                if (target != null && s.Pc == target) d *= 0.5f; // keep on the one he's after
                if (d < bd) { bd = d; best = s; }
            }
            if (best != null)
            {
                bool fresh = target == null || M != Mode.Chase && M != Mode.Startled;
                target = best.Pc; TargetName = best.Name; lastSeenPos = best.Feet; lastSeenAt = now;
                if (fresh)
                {
                    Chore = -1; path.Clear(); Look = 0f;
                    Enter(Mode.Startled, now, M == Mode.Hunt || M == Mode.Investigate ? 0.25f : 0.7f);
                    Act?.Invoke("spot", best.Name);
                    Worry(best.Feet, 1f);
                }
                return;
            }
            // footsteps: running or jumping near him gives you away
            if (M != Mode.Chase && M != Mode.Startled)
                foreach (var s in players)
                {
                    float g; if (grace.TryGetValue(s.Name, out g) && now < g) continue;
                    float d = (s.Feet - Pos).magnitude;
                    if (s.Moving > 3.4f && d < 9f && (s.Feet - Home).magnitude < Config.HouseRadius.Value) { Hear(s.Feet, now, "steps"); break; }
                }
        }

        // things thrown or knocked over near him (NeighborLab: Distraction)
        static readonly Collider[] near = new Collider[256];
        static void Listen(float now)
        {
            if (M == Mode.Chase || M == Mode.Startled || M == Mode.Stunned || M == Mode.Catch) return;
            int n = Physics.OverlapSphereNonAlloc(Pos + Vector3.up, 13f, near, -1, QueryTriggerInteraction.Ignore);
            Rigidbody loudest = null; float lv = 5.5f;
            for (int i = 0; i < n; i++)
            {
                var rb = near[i].attachedRigidbody;
                if (rb == null || rb.isKinematic) continue;
                float v = rb.velocity.magnitude;
                if (v > lv && rb.GetComponentInParent<PlayerController>() == null) { lv = v; loudest = rb; }
            }
            if (loudest != null) Hear(loudest.position, now, "clatter");
        }

        public static void Hear(Vector3 at, float now, string what)
        {
            if (!Present || M == Mode.Chase || M == Mode.Startled || M == Mode.Stunned || M == Mode.Catch) return;
            if ((at - Home).magnitude > Config.HouseRadius.Value) return;
            if (M == Mode.Investigate && (at - noiseAt).sqrMagnitude < 4f) return;
            noiseAt = at; Chore = -1; Look = 0f;
            Enter(Mode.Investigate, now, 25f);
            PlanTo(at, now);
            Act?.Invoke("hear", what);
        }

        // ---------- chase, hunt, catch ----------
        static void Chase(float now, float dt)
        {
            if (target == null || !Alive(target)) { StartHunt(now, lastSeenPos, 20f); return; }
            var tf = target.PlayerFeetPosition;
            bool sees = now - lastSeenAt < 0.35f;
            if ((tf - Home).magnitude > Config.HouseRadius.Value) { GiveUp(now); return; }
            if (sees)
            {
                if ((tf - Pos).magnitude < 1.35f && Mathf.Abs(tf.y - Pos.y) < 1.6f) { Enter(Mode.Catch, now, 0.9f); Act?.Invoke("catch", TargetName); return; }
                if (now >= nextPlan || path.Count == 0) { nextPlan = now + 0.4f; PlanTo(tf, now); }
            }
            else if (now - lastSeenAt > 8f) { StartHunt(now, lastSeenPos, Rand(30f, 60f)); return; }
            else if (path.Count == 0 || (goal - lastSeenPos).sqrMagnitude > 1f) PlanTo(lastSeenPos, now);
            if (MoveAlong(now, dt, Config.RunSpeed.Value) && !sees) StartHunt(now, lastSeenPos, Rand(30f, 60f));
        }

        static void GiveUp(float now)
        {
            Act?.Invoke("lose", TargetName);
            target = null; TargetName = "";
            Enter(Mode.Away, now, 0f); PlanTo(Home, now);
        }

        static void FinishCatch(float now)
        {
            var pc = target; string who = TargetName;
            target = null; TargetName = "";
            if (pc != null && Alive(pc))
            {
                grace[who] = now + 10f;
                Worry(pc.PlayerFeetPosition, 3f);
                Catches++;
                Caught?.Invoke(pc, who);
            }
            Enter(Mode.Look, now, 2.5f); huntUntil = 0f;
        }

        static void StartHunt(float now, Vector3 around, float secs)
        {
            target = null; TargetName = "";
            huntUntil = now + secs; lastSeenPos = around;
            foreach (var s in Spots) s.Searched = false;
            Act?.Invoke("search", "");
            NextSearch(now);
        }

        // NeighborLab's hunt(): go to the nearest unsearched key point near where he lost you, look around, repeat
        static void NextSearch(float now)
        {
            if (now >= huntUntil || Spots.Count == 0) { huntUntil = 0f; Enter(Mode.Walk, now, 0f); Chore = -1; Act?.Invoke("calm", ""); return; }
            int best = -1; float bs = float.MaxValue;
            for (int i = 0; i < Spots.Count; i++)
            {
                var s = Spots[i]; if (s.Searched) continue;
                float d = (s.Pos - lastSeenPos).magnitude;
                if (d > 22f) continue;
                float score = d - s.Worry * 2f + Rand(0f, 3f);
                if (score < bs) { bs = score; best = i; }
            }
            if (best < 0) { foreach (var s in Spots) s.Searched = false; huntUntil = Mathf.Min(huntUntil, now + 8f); best = rng.Next(Spots.Count); }
            Spots[best].Searched = true; searchSpot = best;
            Enter(Mode.Hunt, now, 0f);
            PlanTo(Spots[best].Pos, now);
        }

        static void Hunt(float now, float dt)
        {
            if (MoveAlong(now, dt, Config.RunSpeed.Value * 0.62f)) Enter(Mode.Look, now, 4.5f);
        }

        static void Investigate(float now, float dt)
        {
            if (MoveAlong(now, dt, Config.WalkSpeed.Value * 1.8f) || now >= modeUntil)
            {
                huntUntil = now + 15f; lastSeenPos = noiseAt;
                foreach (var s in Spots) s.Searched = false;
                Enter(Mode.Look, now, 4f);
            }
        }

        static void Worry(Vector3 at, float amount)
        {
            int best = -1; float bd = 8f;
            for (int i = 0; i < Spots.Count; i++) { float d = (Spots[i].Pos - at).magnitude; if (d < bd) { bd = d; best = i; } }
            if (best >= 0) Spots[best].Worry = Mathf.Min(Spots[best].Worry + amount, 12f);
            foreach (var s in Spots) s.Worry *= 0.97f;
        }

        // ---------- hits (NeighborLab: OnCollisionEnter → stunned) ----------
        public static bool Hit(float speed, bool arrow, PlayerController by, float now)
        {
            if (!Present || M == Mode.Catch) return false;
            if (now < stunImmuneUntil || M == Mode.Stunned) { Act?.Invoke("bump", ""); return false; }
            if (speed < Config.StunSpeed.Value) { Act?.Invoke("bump", ""); if (by != null && M != Mode.Chase) { lastSeenPos = by.PlayerFeetPosition; Hear(lastSeenPos, now, "poke"); } return false; }
            if (by != null) lastSeenPos = by.PlayerFeetPosition;
            target = null; TargetName = ""; path.Clear(); Speed = 0f;
            Enter(Mode.Stunned, now, 5f);
            Act?.Invoke("stun", "");
            return true;
        }

        // ======================================================================
        // walking: a graph of the spots in his house, joined where he can walk straight between them
        static void BuildGraph(float now)
        {
            graphDirty = false; nextGraph = now + 30f;
            foreach (var s in Spots) s.Links.Clear();
            for (int i = 0; i < Spots.Count; i++)
                for (int j = i + 1; j < Spots.Count; j++)
                    if ((Spots[i].Pos - Spots[j].Pos).sqrMagnitude < 30f * 30f && Walkable(Spots[i].Pos, Spots[j].Pos)) { Spots[i].Links.Add(j); Spots[j].Links.Add(i); }
        }

        static bool Walkable(Vector3 a, Vector3 b)
        {
            if (!Clear(a + Vector3.up * 0.7f, b + Vector3.up * 0.7f, null, 0.2f)) return false;
            if (!Clear(a + Vector3.up * 1.5f, b + Vector3.up * 1.5f, null, 0.2f)) return false;
            // floor all the way, no big drops or climbs
            int steps = Mathf.CeilToInt((b - a).magnitude / 0.8f);
            float y = a.y;
            for (int k = 1; k <= steps; k++)
            {
                var p = Vector3.Lerp(a, b, (float)k / steps); p.y = y;
                float g = Ground(p, float.NaN);
                if (float.IsNaN(g) || Mathf.Abs(g - y) > 0.65f) return false;
                y = g;
            }
            return true;
        }

        static void PlanTo(Vector3 to, float now)
        {
            goal = to; path.Clear();
            if (Walkable(Pos, to) || Spots.Count == 0) { path.Add(to); return; }
            int from = Nearest(Pos, true), end = Nearest(to, true);
            if (from < 0 || end < 0) { path.Add(to); return; }
            // A* over the spots
            var gScore = new Dictionary<int, float> { { from, 0f } }; var came = new Dictionary<int, int>();
            var open = new List<int> { from }; var closed = new HashSet<int>();
            while (open.Count > 0)
            {
                int cur = open[0]; float cf = float.MaxValue;
                foreach (var o in open) { float f = gScore[o] + (Spots[o].Pos - Spots[end].Pos).magnitude; if (f < cf) { cf = f; cur = o; } }
                if (cur == end) break;
                open.Remove(cur); closed.Add(cur);
                foreach (var nb in Spots[cur].Links)
                {
                    if (closed.Contains(nb)) continue;
                    float gs = gScore[cur] + (Spots[cur].Pos - Spots[nb].Pos).magnitude;
                    float old; if (gScore.TryGetValue(nb, out old) && gs >= old) continue;
                    gScore[nb] = gs; came[nb] = cur; if (!open.Contains(nb)) open.Add(nb);
                }
            }
            var chain = new List<Vector3>();
            if (gScore.ContainsKey(end)) { int c = end; chain.Add(Spots[c].Pos); while (came.ContainsKey(c)) { c = came[c]; chain.Add(Spots[c].Pos); } chain.Reverse(); }
            else chain.Add(Spots[from].Pos);
            path.AddRange(chain); path.Add(to);
        }

        static readonly List<int> order = new List<int>();
        static int Nearest(Vector3 p, bool reachable)
        {
            order.Clear();
            for (int i = 0; i < Spots.Count; i++) order.Add(i);
            order.Sort((a, b) => (Spots[a].Pos - p).sqrMagnitude.CompareTo((Spots[b].Pos - p).sqrMagnitude));
            if (order.Count == 0) return -1;
            if (!reachable) return order[0];
            // the closest one he can walk straight to (tries the nearest few)
            for (int k = 0; k < order.Count && k < 6; k++)
            {
                var sp = Spots[order[k]];
                if ((sp.Pos - p).sqrMagnitude < 0.25f || Walkable(p, sp.Pos)) return order[k];
            }
            return order[0];
        }

        // follow the path; true once he's there
        static bool MoveAlong(float now, float dt, float speed)
        {
            if (path.Count == 0) { Speed = Mathf.MoveTowards(Speed, 0f, dt * 8f); return true; }
            var next = path[0];
            var flat = next - Pos; flat.y = 0f;
            if (flat.magnitude < 0.3f + Speed * dt) { path.RemoveAt(0); if (path.Count == 0) { Speed = 0f; return true; } return false; }
            // skip ahead when he can walk straight to the one after
            if (path.Count > 1 && now >= nextSkip) { nextSkip = now + 0.3f; if (Walkable(Pos, path[1])) path.RemoveAt(0); }

            FaceTo(next, dt, M == Mode.Chase ? 420f : 220f);
            float turn = Mathf.Clamp01(1f - Vector3.Angle(Fwd(), flat) / 100f);
            Speed = Mathf.MoveTowards(Speed, speed * (0.25f + 0.75f * turn), dt * 9f);
            Step(dt);

            // stuck? (NeighborLab: StuckCheck)
            if (now >= stuckCheckAt)
            {
                if ((Pos - stuckFrom).magnitude < 0.15f && Speed > 0.2f)
                {
                    stuckTries++;
                    if (stuckTries >= 3) { Main.Log.Msg("The Hermit was stuck; he goes back to his chores."); stuckTries = 0; var n = Nearest(Pos, false); if (n >= 0) Pos = Spots[n].Pos; Chore = -1; target = null; TargetName = ""; huntUntil = 0f; Enter(Mode.Walk, now, 0f); path.Clear(); }
                    else PlanTo(goal, now);
                }
                else stuckTries = 0;
                stuckFrom = Pos; stuckCheckAt = now + 1.5f;
            }
            return false;
        }

        static void FaceTo(Vector3 at, float dt, float rate)
        {
            var to = at - Pos; to.y = 0f;
            if (to.sqrMagnitude < 0.0004f) return;
            Yaw = Mathf.MoveTowardsAngle(Yaw, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg, rate * dt);
        }

        static void Step(float dt)
        {
            if (Speed < 0.01f) return;
            var dir = Fwd(); float dist = Speed * dt;
            if (Blocked(dir, dist + 0.35f))
            {
                // slide round small things
                foreach (float a in new[] { 35f, -35f, 70f, -70f })
                {
                    var d2 = Quaternion.Euler(0f, a, 0f) * dir;
                    if (!Blocked(d2, dist + 0.35f)) { dir = d2; dist *= 0.7f; goto go; }
                }
                Speed *= 0.5f; return;
            }
        go:
            var next = Pos + dir * dist;
            float g = Ground(next, float.NaN);
            if (float.IsNaN(g) || g - Pos.y > 0.6f) { Speed = 0f; return; }
            next.y = g;
            Pos = next;
        }

        // something in the way at knee or chest height? Doors he opens; loose things he walks through
        static bool Blocked(Vector3 dir, float dist)
        {
            for (int k = 0; k < 2; k++)
            {
                var from = Pos + Vector3.up * (k == 0 ? 0.55f : 1.3f) - dir * 0.1f;
                var hits = Physics.SphereCastAll(from, 0.22f, dir, dist, -1, QueryTriggerInteraction.Ignore);
                foreach (var h in hits)
                {
                    if (h.collider == null || h.distance <= 0f || Passable(h.collider)) continue; // already touching at the start: a wall beside him, not ahead
                    var door = h.collider.GetComponentInParent<Door>();
                    if (door != null) { OpenDoor(door); continue; }
                    return true;
                }
            }
            return false;
        }

        static bool Passable(Collider c)
        {
            if (c.isTrigger) return true;
            if (c.GetComponentInParent<PlayerController>() != null) return true;
            var rb = c.attachedRigidbody;
            if (rb == null) return false;
            if (!rb.isKinematic) return true;
            return c.bounds.size.magnitude < 0.9f; // small docked things
        }

        static void OpenDoor(Door d)
        {
            try
            {
                if (!d.IsOpen) { d.SetOpen(true); Act?.Invoke("door", ""); }
                if (openedDoor != null && openedDoor != d) CloseDoor();
                openedDoor = d; doorCloseAt = Time.realtimeSinceStartup + 4f;
            }
            catch { }
        }

        static void KeepDoor(float now)
        {
            if (openedDoor == null) return;
            // shut it behind him once he's through (NeighborLab: Door.close)
            if (now >= doorCloseAt && (openedDoor.transform.position - Pos).magnitude > 2.5f) CloseDoor();
        }

        static void CloseDoor() { try { if (openedDoor != null && openedDoor.IsOpen) openedDoor.SetOpen(false); } catch { } openedDoor = null; }

        // ---------- the world ----------
        // a clear line from a to b; things belonging to "ignore" (the player he's looking at) don't count
        static bool Clear(Vector3 a, Vector3 b, Transform ignore, float radius)
        {
            var d = b - a; float len = d.magnitude; if (len < 0.01f) return true; d /= len;
            var hits = radius > 0f ? Physics.SphereCastAll(a, radius, d, len, -1, QueryTriggerInteraction.Ignore) : Physics.RaycastAll(a, d, len - 0.1f, -1, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
            {
                if (h.collider == null || radius > 0f && h.distance <= 0f) continue;
                if (ignore != null && h.collider.transform.IsChildOf(ignore)) continue;
                if (Passable(h.collider)) continue;
                if (radius > 0f && h.collider.GetComponentInParent<Door>() != null) continue; // he can go through doors
                return false;
            }
            return true;
        }

        // floor under p: look down from waist height so ceilings and roofs above don't count
        public static float Ground(Vector3 p, float fallback)
        {
            var hits = Physics.RaycastAll(p + Vector3.up * 0.9f, Vector3.down, 4f, -1, QueryTriggerInteraction.Ignore);
            float best = float.NaN;
            foreach (var h in hits)
            {
                if (h.collider == null || Passable(h.collider)) continue;
                if (float.IsNaN(best) || h.point.y > best) best = h.point.y;
            }
            return float.IsNaN(best) ? fallback : best;
        }

        public static string StateBody()
        {
            return Wire.V(Pos) + "," + Wire.F(Yaw) + "," + (int)M + "," + Wire.F(Speed) + "," + Wire.F(Look) + "," +
                   (M == Mode.Chore && Chore >= 0 && Chore < Spots.Count ? Spots[Chore].Kind : -1) + "," + Wire.Clean(TargetName).Replace(",", " ");
        }

        public static string Describe()
        {
            if (!Present) return "away";
            return M + (TargetName.Length > 0 ? " (after " + TargetName + ")" : "") + (sleeping ? ", dozing (nobody near)" : "") + " at " + Wire.V(Pos);
        }
    }
}
