// Server half: the board, the hunts, the monsters, carving and rewards.
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using ATT.Saving;
using Alta.Chunks;
using Alta.Networking;
using HarmonyLib;
using UnityEngine;
using Random = System.Random;

namespace TownshipHunts
{
    public static class ServerHalf
    {
        sealed class Msg { public Connection C; public uint Kind; public string Body; }

        sealed class Active
        {
            public HuntDef Def;
            public string Taker;
            public float Started, Deadline;
            public NetworkEntity Entity;
            public HealthObject Health;
            public Vector3 LastPos;
            public bool Spawned;
            public float WaitUntil;     // Emberwyrm: wait for it to appear
            public BeastServer.Beast Beast;
        }

        sealed class Carcass
        {
            public int Id;
            public HuntDef Def;
            public Vector3 Pos;
            public float Expires;
            public readonly Dictionary<string, int> Left = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }

        static ISocket attached;
        static float nextAttach, nextState, nextTarget, nextBeastSend;
        static readonly Queue<Msg> queue = new Queue<Msg>();
        static readonly HashSet<Connection> modded = new HashSet<Connection>();
        static readonly Dictionary<Connection, float> rate = new Dictionary<Connection, float>();
        static readonly Dictionary<Connection, float> hitRate = new Dictionary<Connection, float>();
        static readonly Queue<Action> posted = new Queue<Action>();
        static readonly Random rng = new Random();

        static Active active;
        static readonly float[] restUntil = new float[8];
        static readonly List<Carcass> carcasses = new List<Carcass>();
        static int nextCarcassId = 1;
        static NetworkEntity board; static bool boardUp;
        static float nextBoardTry;
        static string lastResult = "";

        static float Now() { return Time.realtimeSinceStartup; }

        public static void Tick()
        {
            float now = Now();
            if (now >= nextAttach) { nextAttach = now + 1f; Attach(); }
            for (int i = 0; i < 64; i++)
            {
                Msg m;
                lock (queue) { if (queue.Count == 0) break; m = queue.Dequeue(); }
                try { Handle(m, now); } catch (Exception ex) { Main.Log.Warning("Township Hunts handler: " + ex.Message); }
            }
            RunPosted();
            RunTimed();
            try { BowSkills.ServerTick(); } catch (Exception ex) { Main.Log.Warning("Bow skills: " + ex.Message); }
            KeepBoard(now);
            BeastServer.Broadcast = Broadcast;
            BeastServer.Died = BeastDied;
            BeastServer.Tick(now, Time.deltaTime);
            if (now >= nextBeastSend) { nextBeastSend = now + 0.1f; foreach (var b in BeastServer.All) if (b.Phase != BeastPhase.Dead) Broadcast(Wire.KBeast, BeastServer.StateOf(b)); }
            if (active != null) Think(now);
            for (int i = carcasses.Count - 1; i >= 0; i--)
                if (now > carcasses[i].Expires) { Broadcast(Wire.KCarcassGone, carcasses[i].Id.ToString()); carcasses.RemoveAt(i); }
            if (now >= nextState) { nextState = now + 2f; Broadcast(Wire.KState, State(now)); }
        }

        // ---------- network ----------

        static void Attach()
        {
            var s = Socket.Current;
            if (s == null || !s.IsServer || s.TransportSocket == null || ReferenceEquals(s, attached)) return;
            attached = s; modded.Clear();
            s.ConnectionCreated += Register;
            foreach (var c in s.Connections) Register(c);
            Main.Log.Msg("Township Hunts server half attached on message " + Wire.WireType);
        }

        static void Register(Connection c) { c.SetHandler((MessageType)Wire.WireType, Receive); }

        static void Receive(Connection c, Alta.Serialization.Stream s)
        {
            uint ver = 0, kind = 0; string body = null;
            try { Wire.Codec(s, ref ver, ref kind, ref body); } catch { return; }
            if (ver != Wire.Ver || body == null || body.Length > 120) return;
            lock (queue) if (queue.Count < 256) queue.Enqueue(new Msg { C = c, Kind = kind, Body = body });
        }

        static void Handle(Msg m, float now)
        {
            if (m.Kind == Wire.KHello)
            {
                modded.Add(m.C);
                SendBoard(m.C);
                Wire.Send(m.C, Wire.KState, State(now));
                foreach (var k in carcasses) Wire.Send(m.C, Wire.KCarcass, CarcassBody(k, UserOf(m.C)));
                foreach (var b in BeastServer.All) Wire.Send(m.C, Wire.KBeast, BeastServer.StateOf(b));
                return;
            }
            if (m.Kind == Wire.KBeastHit) { BeastHit(m, now); return; }
            if (m.Kind == Wire.KForm) { var fp = m.Body.Split(','); if (fp.Length >= 2) Broadcast(Wire.KFormOut, fp[0] + "," + (fp[1] == "1" ? "1" : "0")); return; }
            if (m.Kind == Wire.KStrike) { Strike(m, now); return; }
            if (m.Kind == Wire.KBurst) { HeatBurst(m, now); return; }
            if (m.Kind == Wire.KBow) { BowShot(m, now); return; }
            float last;
            if (rate.TryGetValue(m.C, out last) && now - last < 0.5f) return;
            rate[m.C] = now;
            string user = UserOf(m.C);
            if (m.Kind == Wire.KTake)
            {
                int n;
                if (!int.TryParse(m.Body, out n) || n < 0 || n >= Defs.All.Count) return;
                string why = Take(Defs.All[n], user, now);
                Wire.Send(m.C, Wire.KSay, why);
            }
            else if (m.Kind == Wire.KGiveUp)
            {
                if (active == null || !string.Equals(active.Taker, user, StringComparison.OrdinalIgnoreCase)) return;
                End(false, user + " gave up the hunt for the " + active.Def.Name + ".");
            }
            else if (m.Kind == Wire.KCarve)
            {
                int id;
                if (!int.TryParse(m.Body, out id)) return;
                Carve(m.C, user, id, now);
            }
        }

        static void Broadcast(uint kind, string body)
        {
            List<Connection> dead = null;
            foreach (var c in modded)
            {
                bool gone = false;
                try { gone = c == null || c.IsDisposed; } catch { gone = true; }
                if (gone) (dead = dead ?? new List<Connection>()).Add(c);
                else Wire.Send(c, kind, body);
            }
            if (dead != null) foreach (var c in dead) { modded.Remove(c); rate.Remove(c); }
        }

        static void Say(string text) { Main.Log.Msg(text); Broadcast(Wire.KSay, text); }

        static string UserOf(Connection c)
        {
            try { return c.UserInfo == null ? "" : (c.UserInfo.Username ?? ""); } catch { return ""; }
        }

        // ---------- board ----------

        static void SendBoard(Connection c)
        {
            string body = Config.HasBoard.Value
                ? Wire.V(new Vector3(Config.BoardX.Value, Config.BoardY.Value, Config.BoardZ.Value)) + "," + Wire.F(Config.BoardYaw.Value)
                : "none";
            if (c != null) Wire.Send(c, Wire.KBoard, body); else Broadcast(Wire.KBoard, body);
        }

        static void KeepBoard(float now)
        {
            if (!Config.HasBoard.Value || now < nextBoardTry) return;
            if (boardUp) return;
            nextBoardTry = now + 5f;
            if (Player.AllPlayers == null) return;
            var prefab = FindPrefab("Quest_Board", 57298);
            if (prefab == null) { Main.Log.Warning("Township Hunts: the game's Quest_Board wasn't found; the notices show on their own."); nextBoardTry = now + 600f; return; }
            var pos = new Vector3(Config.BoardX.Value, Config.BoardY.Value, Config.BoardZ.Value);
            var rot = Quaternion.Euler(0f, Config.BoardYaw.Value + Config.BoardYawOffset.Value, 0f);
            board = SpawnAt(prefab, pos, rot, 1f, SaveMode.Ignore);
            if (!ReferenceEquals(board, null)) { boardUp = true; Main.Log.Msg("Hunt board stands at " + Wire.V(pos)); }
            else nextBoardTry = now + 30f;
        }

        static void RemoveBoard()
        {
            if (board != null) { try { board.Spawner.Destroy(board); } catch { } }
            board = null; boardUp = false;
        }

        static void SetBoard(Player pl)
        {
            var head = pl.PlayerController.Head;
            var fwd = head.forward; fwd.y = 0f; if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.forward; fwd.Normalize();
            var at = head.position + fwd * 2f;
            at.y = Ground(at, head.position.y - 1.6f);
            // notices face the player who placed it
            float yaw = Quaternion.LookRotation(-fwd).eulerAngles.y;
            Config.HasBoard.Value = true;
            Config.BoardX.Value = at.x; Config.BoardY.Value = at.y; Config.BoardZ.Value = at.z; Config.BoardYaw.Value = yaw;
            Config.Save();
            RemoveBoard(); nextBoardTry = 0f;
            SendBoard(null);
        }

        // ---------- hunts ----------

        static bool EmberwyrmLoaded { get { return Ember.Type != null; } }

        public static string Available(HuntDef d, float now)
        {
            if (d.IsEmberwyrm && !EmberwyrmLoaded) return "missing";
            if (d.IsEmberwyrm && Ember.TamedBy() != "") return "tamed by " + Ember.TamedBy();
            if (now < restUntil[d.Index]) return "rest";
            return "";
        }

        static string Take(HuntDef d, string user, float now)
        {
            if (active != null)
                return string.Equals(active.Taker, user, StringComparison.OrdinalIgnoreCase)
                    ? "You're already hunting the " + active.Def.Name + "."
                    : active.Taker + " has already taken the hunt for the " + active.Def.Name + ". Join them!";
            string a = Available(d, now);
            if (a == "missing") return "The Emberwyrm isn't on this server.";
            if (a == "rest") return "The " + d.Name + " has been hunted recently. Try again in " + Mathf.CeilToInt((restUntil[d.Index] - now) / 60f) + " min.";
            if (a != "") return "The Emberwyrm is " + a + ". It can't be hunted.";
            var pl = FindPlayer(user);
            if (pl == null) return "Couldn't find you in the world.";
            if (!Start(d, pl, now, out string why)) return why;
            Say(user + " took the hunt: " + d.Name + ". " + Mathf.RoundToInt(Config.TimeLimitMinutes.Value) + " minutes to slay it. Follow the ember.");
            return "Hunt taken. The " + d.Name + " is " + Where(pl.PlayerController.Head.position, active.LastPos) + ". Follow the ember.";
        }

        static bool Start(HuntDef d, Player pl, float now, out string why)
        {
            why = null;
            var a = new Active { Def = d, Taker = PlayerName(pl), Started = now, Deadline = now + Config.TimeLimitMinutes.Value * 60f };
            if (d.IsEmberwyrm)
            {
                if (!Ember.Alive()) { if (!Ember.Spawn(pl)) { why = "The Emberwyrm wouldn't come."; return false; } }
                a.WaitUntil = now + 10f;
                a.Spawned = true;
                active = a;
                return true;
            }
            var origin = pl.PlayerController.Head.position;
            var pos = origin;
            for (int tries = 0; tries < 12; tries++)
            {
                float ang = (float)(rng.NextDouble() * Math.PI * 2);
                float dist = Mathf.Lerp(Config.MinDistance.Value, Config.MaxDistance.Value, (float)rng.NextDouble());
                pos = origin + new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * dist;
                float g = Ground(pos, float.NaN);
                if (!float.IsNaN(g) && Mathf.Abs(g - origin.y) < 40f) { pos.y = g + 0.5f; break; }
                pos.y = origin.y;
            }
            if (d.Beast >= 0)
            {
                a.Beast = BeastServer.Spawn((BeastKind)d.Beast, pos, d.HealthTimes);
                a.LastPos = a.Beast.Pos; a.Spawned = true;
                active = a;
                return true;
            }
            var prefab = FindPrefab(d.Creature, d.CreatureHash);
            if (prefab == null) { why = "The " + d.Name + " couldn't be found in this game version."; return false; }
            var e = SpawnAt(prefab, pos, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), d.Scale, SaveMode.Ignore);
            if (e == null) { why = "The " + d.Name + " couldn't be spawned."; return false; }
            a.Entity = e; a.LastPos = pos; a.Spawned = true;
            var healths = e.GetComponentsInChildren<HealthObject>(true);
            foreach (var h in healths)
            {
                try { h.MaxHealth = h.MaxHealth * d.HealthTimes; h.Health = h.MaxHealth; } catch { }
            }
            a.Health = e.GetComponent<HealthObject>(); // parts (arms, shells) can break without killing it
            active = a;
            Main.Log.Msg(d.Name + " spawned at " + Wire.V(pos) + " (" + ((NetworkPrefab)e.Prefab).name + " x" + d.Scale + ", health x" + d.HealthTimes + ")");
            return true;
        }

        static void Think(float now)
        {
            var a = active;
            if (now > a.Deadline) { End(false, "The hunt for the " + a.Def.Name + " was called off: time ran out."); return; }
            if (a.Def.IsEmberwyrm)
            {
                Vector3 p;
                if (Ember.Position(out p)) { a.LastPos = p; a.WaitUntil = 0f; }
                else if (now > a.WaitUntil && a.WaitUntil > 0f) { End(false, "The Emberwyrm never showed up."); return; }
                // its death comes through the Die hook
            }
            else if (a.Beast != null)
            {
                a.LastPos = a.Beast.Pos;
                // its death comes through BeastDied
            }
            else
            {
                bool gone = a.Entity == null || a.Entity.gameObject == null;
                bool dead = gone || (a.Health != null && a.Health.Health <= 0f);
                if (!gone) a.LastPos = a.Entity.transform.position;
                if (dead) { Slain(a.Def, a.LastPos, now); return; }
            }
            if (now >= nextTarget)
            {
                nextTarget = now + 0.5f;
                Broadcast(Wire.KTarget, a.Def.Index + "," + Wire.V(a.LastPos + Vector3.up * (2.5f * a.Def.Scale)));
            }
        }

        static string Where(Vector3 from, Vector3 to)
        {
            var d = to - from; d.y = 0f;
            if (d.magnitude < 5f) return "right here";
            string[] names = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };
            float ang = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg; if (ang < 0f) ang += 360f;
            return "about " + Mathf.RoundToInt(d.magnitude / 5f) * 5 + " m " + names[Mathf.RoundToInt(ang / 45f) % 8];
        }

        static void End(bool won, string text)
        {
            var a = active;
            active = null;
            if (a == null) return;
            if (!won && !a.Def.IsEmberwyrm && a.Entity != null)
            {
                try { a.Entity.Spawner.Destroy(a.Entity); } catch { }
            }
            if (!won && a.Def.IsEmberwyrm) Ember.SendHome();
            if (!won && a.Beast != null && a.Beast.Phase != BeastPhase.Dead) BeastServer.Remove(a.Beast);
            lastResult = text;
            Broadcast(Wire.KTarget, "none");
            Say(text);
            Broadcast(Wire.KState, State(Now()));
        }

        static void Slain(HuntDef d, Vector3 at, float now)
        {
            var hunters = new List<Player>();
            foreach (var ip in Player.AllPlayers)
            {
                var p = ip as Player;
                if (p == null || p.PlayerController == null) continue;
                if ((p.PlayerController.Head.position - at).magnitude <= Config.HuntersRange.Value) hunters.Add(p);
            }
            bool wasActive = active != null && active.Def == d;
            restUntil[d.Index] = now + Config.RestMinutes.Value * 60f;
            at.y = Ground(at + Vector3.up * 2f, at.y);
            var k = new Carcass { Id = nextCarcassId++, Def = d, Pos = at, Expires = now + 600f };
            foreach (var p in hunters) k.Left[PlayerName(p)] = Config.CarvesEach.Value;
            if (wasActive && !k.Left.ContainsKey(active.Taker)) k.Left[active.Taker] = Config.CarvesEach.Value;
            carcasses.Add(k);
            // coins for each hunter, dropped at the carcass
            var coin = FindPrefab("GoldCoin", 61648);
            if (coin != null) for (int i = 0; i < d.Coins * Math.Max(1, k.Left.Count); i++) SpawnItem(coin, at + Vector3.up * 1f);
            foreach (var c in modded) Wire.Send(c, Wire.KCarcass, CarcassBody(k, UserOf(c)));
            var names = new StringBuilder();
            foreach (var n in k.Left.Keys) names.Append(names.Length > 0 ? ", " : "").Append(n);
            string text = "The " + d.Name + " has fallen! Hunters: " + (names.Length > 0 ? names.ToString() : "none") + ". Carve it before it rots.";
            if (wasActive) End(true, text);
            else Say(text);
        }

        static void BeastDied(BeastServer.Beast b)
        {
            HuntDef def = null;
            if (active != null && active.Beast == b) def = active.Def;
            else def = Defs.All.Find(x => x.Beast == (int)b.Kind);
            if (def != null) Slain(def, b.Pos, Now());
        }

        static void BeastHit(Msg m, float now)
        {
            float last;
            if (hitRate.TryGetValue(m.C, out last) && now - last < 0.2f) return;
            hitRate[m.C] = now;
            var p = m.Body.Split(',');
            int id; float[] f;
            if (p.Length < 6 || !int.TryParse(p[0], out id) || !Wire.Floats(p, 1, 4, out f)) return;
            var b = BeastServer.All.Find(x => x.Id == id);
            if (b == null) return;
            PlayerController by = null;
            try { by = m.C.Player != null ? m.C.Player.PlayerController : null; } catch { }
            float mult = 1f;
            if (p.Length >= 7) { float[] mm; if (Wire.Floats(p, 6, 1, out mm)) mult = mm[0]; }
            BeastServer.TakeHit(b, new Vector3(f[0], f[1], f[2]), f[3], p[5] == "1", by, now, mult);
        }

        // ---------- the Hingeblade ----------

        static PlayerController PcOf(Connection c) { try { return c.Player != null ? c.Player.PlayerController : null; } catch { return null; } }

        static PropertyInfo linkProp; static MethodInfo getEntity;
        static NetworkEntity EntityById(uint id)
        {
            try
            {
                var mgr = SpawnHelper.Manager;
                if (mgr == null) return null;
                if (linkProp == null) linkProp = typeof(Alta.Networking.SpawnManager).GetProperty("LinkProvider", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                var lp = linkProp == null ? null : linkProp.GetValue(mgr, null);
                if (lp == null) return null;
                if (getEntity == null)
                    foreach (var it in lp.GetType().GetInterfaces())
                    {
                        var mi = it.GetMethod("GetEntity", new[] { typeof(uint) });
                        if (mi != null) { getEntity = mi; break; }
                    }
                return getEntity == null ? null : getEntity.Invoke(lp, new object[] { id }) as NetworkEntity;
            }
            catch { return null; }
        }

        static void Strike(Msg m, float now)
        {
            float last;
            if (hitRate.TryGetValue(m.C, out last) && now - last < 0.2f) return;
            hitRate[m.C] = now;
            var p = m.Body.Split(','); uint id; float[] f;
            if (p.Length < 3 || !uint.TryParse(p[0], out id) || !Wire.Floats(p, 1, 2, out f)) return;
            var pc = PcOf(m.C); var e = EntityById(id);
            if (pc == null || e == null) return;
            if ((e.transform.position - pc.transform.position).magnitude > 6f) return;
            var h = e.GetComponentInChildren<HealthObject>();
            if (h == null || h is PlayerHealth || h.Health <= 0f) return;
            float dmg = Mathf.Clamp(f[0] * 1.5f, 3f, 12f) * Mathf.Clamp(f[1], 0.5f, 1.75f);
            try { h.ReceiveDamage(dmg, 0f, null); } catch (Exception ex) { Main.Log.Warning("Hingeblade strike: " + ex.Message); }
        }

        static readonly Dictionary<Connection, float> burstRate = new Dictionary<Connection, float>();

        static void HeatBurst(Msg m, float now)
        {
            float last;
            if (burstRate.TryGetValue(m.C, out last) && now - last < 2f) return;
            burstRate[m.C] = now;
            var p = m.Body.Split(','); float[] f;
            if (!Wire.Floats(p, 0, 4, out f)) return;
            var at = new Vector3(f[0], f[1], f[2]);
            var pc = PcOf(m.C);
            if (pc == null || (at - pc.transform.position).magnitude > 4f) return;
            float heat = Mathf.Clamp(f[3], 0f, Hingeblade.MaxHeat);
            if (heat < Hingeblade.BurstMin) return;
            float dmg = 15f + heat * 0.5f, radius = 3f;
            Broadcast(Wire.KBurstFx, Wire.V(at) + "," + Wire.F(heat / Hingeblade.MaxHeat));
            foreach (var b in BeastServer.All.ToArray())
                if ((b.Pos + Vector3.up - at).magnitude <= radius + 1.5f) BeastServer.Blast(b, dmg, pc, now);
            Ember.Blast(at, radius + 3f, dmg);
            var done = new HashSet<HealthObject>();
            foreach (var col in Physics.OverlapSphere(at, radius, -1, QueryTriggerInteraction.Collide))
            {
                if (col == null || col.GetComponentInParent<PlayerController>() != null) continue;
                var det = col.GetComponentInParent<Alta.Impact.ImpactDetector>();
                var h = det != null ? det.HealthTarget : col.GetComponentInParent<HealthObject>();
                if (h == null || h is PlayerHealth || !done.Add(h) || h.Health <= 0f) continue;
                try { h.ReceiveDamage(dmg, 0f, null); } catch { }
            }
        }

        public static void CommandBeast(BeastKind kind, Player pl)
        {
            Post(() =>
            {
                var head = pl.PlayerController.Head;
                var fwd = head.forward; fwd.y = 0f; fwd.Normalize();
                BeastServer.Spawn(kind, head.position + fwd * 15f, 1f);
            });
        }

        public static void CommandClearBeasts() { Post(() => { foreach (var b in BeastServer.All.ToArray()) BeastServer.Remove(b); }); }

        static string CarcassBody(Carcass k, string user)
        {
            int left; k.Left.TryGetValue(user ?? "", out left);
            return k.Id + "," + Wire.V(k.Pos) + "," + left + "," + k.Def.Index;
        }

        static void Carve(Connection c, string user, int id, float now)
        {
            var k = carcasses.Find(x => x.Id == id);
            if (k == null) return;
            int left;
            if (!k.Left.TryGetValue(user, out left)) { Wire.Send(c, Wire.KSay, "You weren't part of this hunt."); return; }
            if (left <= 0) { Wire.Send(c, Wire.KSay, "You've carved all you can from it."); return; }
            var pl = FindPlayer(user);
            if (pl == null || (pl.PlayerController.Head.position - k.Pos).magnitude > 6f * Mathf.Max(1f, k.Def.Scale)) return;
            var drop = Roll(k.Def);
            var prefab = drop == null ? null : FindPrefab(drop.Item, drop.Hash);
            if (prefab == null) { Wire.Send(c, Wire.KSay, "Nothing came loose."); return; }
            k.Left[user] = left - 1;
            SpawnItem(prefab, k.Pos + Vector3.up * 0.8f);
            Wire.Send(c, Wire.KCarcass, CarcassBody(k, user));
            Wire.Send(c, Wire.KSay, "Carved: " + Pretty(drop.Item) + (left - 1 > 0 ? "  (" + (left - 1) + " left)" : "  (that's all)"));
            bool any = false;
            foreach (var v in k.Left.Values) if (v > 0) any = true;
            if (!any) k.Expires = now + 20f;
        }

        static Drop Roll(HuntDef d)
        {
            int total = 0; foreach (var x in d.Carves) total += x.Weight;
            int r = rng.Next(total);
            foreach (var x in d.Carves) { if (r < x.Weight) return x; r -= x.Weight; }
            return d.Carves.Count > 0 ? d.Carves[0] : null;
        }

        static string Pretty(string prefab) { return prefab.Replace('_', ' '); }

        public static string State(float now)
        {
            // active|taker|secondsLeft|last result|status0;status1;...
            var sb = new StringBuilder();
            sb.Append(active == null ? -1 : active.Def.Index).Append('|');
            sb.Append(Wire.Clean(active == null ? "" : active.Taker)).Append('|');
            sb.Append(active == null ? 0 : Mathf.Max(0, Mathf.RoundToInt(active.Deadline - now))).Append('|');
            sb.Append(Wire.Clean(lastResult)).Append('|');
            for (int i = 0; i < Defs.All.Count; i++)
            {
                if (i > 0) sb.Append(';');
                string a = Available(Defs.All[i], now);
                if (a == "rest") a = "rest " + Mathf.CeilToInt((restUntil[i] - now) / 60f);
                sb.Append(Wire.Clean(a));
            }
            return sb.ToString();
        }

        // ---------- game helpers ----------

        static readonly Dictionary<string, NetworkPrefab> prefabCache = new Dictionary<string, NetworkPrefab>(StringComparer.OrdinalIgnoreCase);

        public static NetworkPrefab FindPrefab(string name, uint hash)
        {
            NetworkPrefab found;
            if (prefabCache.TryGetValue(name, out found) && found != null) return found;
            found = null;
            foreach (var p in PrefabManager.AllPrefabs)
            {
                if (p == null) continue;
                if (string.Equals(p.name, name, StringComparison.OrdinalIgnoreCase)) { found = p; break; }
                if (hash != 0 && p.Hash == hash) found = p;
            }
            if (found != null) prefabCache[name] = found;
            else Main.Log.Warning("Township Hunts: no prefab called " + name);
            return found;
        }

        static NetworkEntity SpawnAt(NetworkPrefab prefab, Vector3 pos, Quaternion rot, float scale, SaveMode mode)
        {
            try
            {
                var chunk = LocationChunkHelper.GetBestContaining(pos);
                var e = SpawnHelper.Spawn(prefab, SpawnData.Default, chunk, ent =>
                {
                    var t = ent.transform;
                    t.position = pos; t.rotation = rot;
                    if (Mathf.Abs(scale - 1f) > 0.001f) t.localScale = Vector3.one * Mathf.Min(scale, 10f);
                    try { ent.Prefab.SaveMode = mode; } catch { }
                });
                return e;
            }
            catch (Exception ex) { Main.Log.Warning("Township Hunts: couldn't spawn " + prefab.name + ": " + ex.Message); return null; }
        }

        static void SpawnItem(NetworkPrefab prefab, Vector3 at)
        {
            var off = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() * 0.4f, (float)rng.NextDouble() - 0.5f) * 0.8f;
            var e = SpawnAt(prefab, at + off, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), 1f, SaveMode.Base);
            if (e == null) return;
            try
            {
                var rb = e.GetComponentInChildren<Rigidbody>();
                if (rb != null) rb.AddForce(new Vector3(off.x * 3f, 2.5f, off.z * 3f), ForceMode.VelocityChange);
            }
            catch { }
        }

        static float Ground(Vector3 p, float fallback)
        {
            RaycastHit hit;
            if (Physics.Raycast(p + Vector3.up * 60f, Vector3.down, out hit, 400f, -1, QueryTriggerInteraction.Ignore)) return hit.point.y;
            return fallback;
        }

        public static Player FindPlayer(string name)
        {
            string err; return FindPlayer(name, out err);
        }

        public static Player FindPlayer(string name, out string error)
        {
            error = null;
            var list = new List<Player>();
            foreach (var ip in Player.AllPlayers) { var p = ip as Player; if (p != null && p.PlayerController != null) list.Add(p); }
            if (string.IsNullOrEmpty(name))
            {
                if (list.Count == 1) return list[0];
                error = list.Count == 0 ? "Nobody is online." : "Say which player: more than one is online.";
                return null;
            }
            foreach (var p in list) if (string.Equals(PlayerName(p), name, StringComparison.OrdinalIgnoreCase)) return p;
            Player hit = null;
            foreach (var p in list)
                if (PlayerName(p).IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    if (hit != null) { error = "\"" + name + "\" matches more than one player."; return null; }
                    hit = p;
                }
            if (hit == null) error = "No online player called \"" + name + "\".";
            return hit;
        }

        public static string PlayerName(Player p)
        {
            try { return p.UserInfo == null || p.UserInfo.Username == null ? p.name : p.UserInfo.Username; } catch { return "?"; }
        }

        // ---------- console commands (run on the main thread) ----------

        public static void Post(Action a) { lock (posted) posted.Enqueue(a); }

        sealed class Timed { public float At; public Action Do; }
        static readonly List<Timed> timed = new List<Timed>();
        public static void After(float secs, Action a) { timed.Add(new Timed { At = Time.realtimeSinceStartup + secs, Do = a }); }
        static void RunTimed()
        {
            float t = Time.realtimeSinceStartup;
            for (int i = timed.Count - 1; i >= 0; i--)
            {
                if (t < timed[i].At) continue;
                var a = timed[i].Do; timed.RemoveAt(i);
                try { a(); } catch (Exception ex) { Main.Log.Warning("Township Hunts timer: " + ex.Message); }
            }
        }

        public static NetworkEntity SpawnLoose(NetworkPrefab prefab, Vector3 pos, Quaternion rot) { return SpawnAt(prefab, pos, rot, 1f, SaveMode.Base); }

        static readonly Dictionary<Connection, float> bowRate = new Dictionary<Connection, float>();
        static void BowShot(Msg m, float now)
        {
            float last;
            if (bowRate.TryGetValue(m.C, out last) && now - last < 0.6f) return;
            bowRate[m.C] = now;
            var p = m.Body.Split(','); uint id; int stage; float[] f;
            if (p.Length < 5 || !uint.TryParse(p[0], out id) || !int.TryParse(p[1], out stage) || !Wire.Floats(p, 2, 3, out f)) return;
            var pc = PcOf(m.C); var e = EntityById(id);
            if (pc == null || e == null) return;
            BowSkills.ServerShot(e, pc, stage, new Vector3(f[0], f[1], f[2]));
        }

        static void RunPosted()
        {
            for (int i = 0; i < 16; i++)
            {
                Action a;
                lock (posted) { if (posted.Count == 0) break; a = posted.Dequeue(); }
                try { a(); } catch (Exception ex) { Main.Log.Warning("Township Hunts command: " + ex.Message); }
            }
        }

        public static void CommandSetBoard(Player pl) { Post(() => SetBoard(pl)); }
        public static void CommandRemoveBoard() { Post(() => { Config.HasBoard.Value = false; Config.Save(); RemoveBoard(); SendBoard(null); }); }
        public static void CommandStart(HuntDef d, Player pl)
        {
            Post(() =>
            {
                if (active != null) End(false, "The hunt for the " + active.Def.Name + " was called off.");
                restUntil[d.Index] = 0f;
                string why;
                if (Start(d, pl, Now(), out why)) Say("A hunt begins: " + d.Name + ", near " + PlayerName(pl) + ". Follow the ember.");
                else Main.Log.Warning(why);
            });
        }
        public static void CommandCancel() { Post(() => { if (active != null) End(false, "The hunt for the " + active.Def.Name + " was called off."); }); }
        public static void CommandRest() { Post(() => { for (int i = 0; i < restUntil.Length; i++) restUntil[i] = 0f; }); }

        public static string Status()
        {
            float now = Now();
            var sb = new StringBuilder();
            sb.Append(Config.HasBoard.Value ? "Board at " + Config.BoardX.Value.ToString("0") + ", " + Config.BoardY.Value.ToString("0") + ", " + Config.BoardZ.Value.ToString("0") : "No board placed (hunts setboard <player>)");
            sb.Append(". ");
            if (active == null) sb.Append("No hunt running.");
            else sb.Append(active.Taker + " is hunting the " + active.Def.Name + " near " + Wire.V(active.LastPos) + ", " + Mathf.CeilToInt((active.Deadline - now) / 60f) + " min left.");
            sb.Append(" Carcasses: ").Append(carcasses.Count).Append('.');
            return sb.ToString();
        }

        // ---------- Emberwyrm, through its own mod ----------

        public static void PatchEmberwyrm(HarmonyLib.Harmony harmony)
        {
            if (Ember.Type == null) { Main.Log.Msg("Emberwyrm isn't loaded; its hunt is hidden."); return; }
            var die = AccessTools.Method(Ember.Type, "Die");
            if (die == null) { Main.Log.Warning("Emberwyrm found but its Die wasn't; slaying it won't finish the hunt."); return; }
            harmony.Patch(die, null, new HarmonyMethod(typeof(ServerHalf), nameof(EmberDied)));
            Main.Log.Msg("Emberwyrm hunt hooked.");
        }

        static void EmberDied(object[] __args)
        {
            try
            {
                Vector3 at = Vector3.zero;
                var d = __args != null && __args.Length > 0 ? __args[0] : null;
                if (d != null) { var f = d.GetType().GetField("Pos"); if (f != null) at = (Vector3)f.GetValue(d); }
                var def = Defs.All.Find(x => x.IsEmberwyrm);
                Slain(def, at, Now());
            }
            catch (Exception ex) { Main.Log.Warning("Township Hunts Emberwyrm hook: " + ex.Message); }
        }

        static class Ember
        {
            static bool looked; static Type type;
            public static Type Type
            {
                get
                {
                    if (!looked) { looked = true; type = Wire.FindType("Emberwyrm", "Emberwyrm.ServerHalf"); }
                    return type;
                }
            }

            static object Dragon()
            {
                if (Type == null) return null;
                var f = Type.GetField("dragon", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                return f == null ? null : f.GetValue(null);
            }

            static object Field(object o, string n)
            {
                if (o == null) return null;
                var f = o.GetType().GetField(n, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                return f == null ? null : f.GetValue(o);
            }

            public static bool Alive()
            {
                var d = Dragon();
                if (d == null) return false;
                var ph = Field(d, "Phase");
                return ph == null || ph.ToString() != "Dead";
            }

            public static bool Position(out Vector3 p)
            {
                p = Vector3.zero;
                var d = Dragon();
                if (d == null || !Alive()) return false;
                var v = Field(d, "Pos");
                if (!(v is Vector3)) return false;
                p = (Vector3)v; return true;
            }

            public static string TamedBy()
            {
                try
                {
                    var cfg = Wire.FindType("Emberwyrm", "Emberwyrm.Config");
                    var f = cfg == null ? null : cfg.GetField("TamedOwner", BindingFlags.Static | BindingFlags.Public);
                    var entry = f == null ? null : f.GetValue(null);
                    var val = entry == null ? null : entry.GetType().GetProperty("Value").GetValue(entry, null) as string;
                    return val ?? "";
                }
                catch { return ""; }
            }

            public static bool Spawn(Player pl)
            {
                try
                {
                    bool hasLair = false;
                    var cfg = Wire.FindType("Emberwyrm", "Emberwyrm.Config");
                    var f = cfg == null ? null : cfg.GetField("HasLair", BindingFlags.Static | BindingFlags.Public);
                    var entry = f == null ? null : f.GetValue(null);
                    if (entry != null) hasLair = (bool)entry.GetType().GetProperty("Value").GetValue(entry, null);
                    MethodInfo m = hasLair ? Type.GetMethod("CommandSpawnAtLair", Type.EmptyTypes) : Type.GetMethod("CommandSpawnNear", new[] { typeof(Player) });
                    if (m == null) return false;
                    m.Invoke(null, hasLair ? new object[0] : new object[] { pl });
                    return true;
                }
                catch (Exception ex) { Main.Log.Warning("Township Hunts: couldn't call the Emberwyrm: " + ex.Message); return false; }
            }

            public static void SendHome() { /* a called-off Emberwyrm hunt leaves the dragon where it is */ }

            // Heat Burst damage on the dragon, through its own fields
            public static void Blast(Vector3 at, float range, float dmg)
            {
                try
                {
                    var d = Dragon();
                    if (d == null || !Alive()) return;
                    Vector3 p; if (!Position(out p) || (p - at).magnitude > range) return;
                    if (Field(d, "Tamed") is bool && (bool)Field(d, "Tamed")) return;
                    var hp = d.GetType().GetField("Hp");
                    float left = (float)hp.GetValue(d) - dmg;
                    hp.SetValue(d, left);
                    if (left <= 0f)
                    {
                        var die = Type.GetMethod("Die", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                        if (die != null) die.Invoke(null, new object[] { d, Time.realtimeSinceStartup });
                    }
                }
                catch (Exception ex) { Main.Log.Warning("Hingeblade burst on the Emberwyrm: " + ex.Message); }
            }
        }
    }
}
