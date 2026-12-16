// Server half: keeps the Hermit in his house, tells every modded player where he is and what he's doing, throws
// out players he catches, keeps his strongbox (the game's own Storage_Chest) and pays out when it's raided.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ATT.Saving;
using Alta.Chunks;
using Alta.Networking;
using UnityEngine;
using Random = System.Random;

namespace TownshipHermit
{
    public static class ServerHalf
    {
        sealed class Msg { public Connection C; public uint Kind; public string Body; }

        static ISocket attached;
        static float nextAttach, nextSend, nextChestTry, nextRaidCheck;
        static readonly Queue<Msg> queue = new Queue<Msg>();
        static readonly HashSet<Connection> modded = new HashSet<Connection>();
        static readonly Dictionary<Connection, float> hitRate = new Dictionary<Connection, float>();
        static readonly Queue<Action> posted = new Queue<Action>();
        static readonly Random rng = new Random();
        static bool loaded, marks;
        static NetworkEntity chest; static bool chestUp;
        static float raidReadyAt; static string raider = ""; static float raidSince;

        static float Now() { return Time.realtimeSinceStartup; }

        public static void Tick()
        {
            float now = Now();
            if (now >= nextAttach) { nextAttach = now + 1f; Attach(); }
            for (int i = 0; i < 64; i++)
            {
                Msg m;
                lock (queue) { if (queue.Count == 0) break; m = queue.Dequeue(); }
                try { Handle(m, now); } catch (Exception ex) { Main.Log.Warning("Township Hermit handler: " + ex.Message); }
            }
            for (int i = 0; i < 16; i++)
            {
                Action a;
                lock (posted) { if (posted.Count == 0) break; a = posted.Dequeue(); }
                try { a(); } catch (Exception ex) { Main.Log.Warning("Township Hermit command: " + ex.Message); }
            }
            if (Player.AllPlayers == null) return;
            if (!loaded) { loaded = true; LoadHouse(); }

            if (Brain.Act == null) { Brain.Act = (what, detail) => Broadcast(Wire.KAct, what + "," + Wire.Clean(detail).Replace(",", " ")); Brain.Caught = ThrowOut; }
            bool want = Config.Enabled.Value && Config.HasHome.Value;
            if (want && !Brain.Present) Brain.Appear(Home(), now);
            if (!want && Brain.Present) { Brain.Vanish(); Broadcast(Wire.KGone, "1"); }
            Brain.Tick(now, Time.deltaTime);
            KeepChest(now);
            if (now >= nextRaidCheck) { nextRaidCheck = now + 0.25f; CheckRaid(now); }
            if (Brain.Present && now >= nextSend) { nextSend = now + 0.1f; Broadcast(Wire.KHermit, Brain.StateBody()); }
        }

        // ---------- network ----------
        static void Attach()
        {
            var s = Socket.Current;
            if (s == null || !s.IsServer || s.TransportSocket == null || ReferenceEquals(s, attached)) return;
            attached = s; modded.Clear();
            s.ConnectionCreated += c => c.SetHandler((MessageType)Wire.WireType, Receive);
            foreach (var c in s.Connections) c.SetHandler((MessageType)Wire.WireType, Receive);
            Main.Log.Msg("Township Hermit server half attached on message " + Wire.WireType);
        }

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
                if (Brain.Present) Wire.Send(m.C, Wire.KHermit, Brain.StateBody()); else Wire.Send(m.C, Wire.KGone, "1");
                if (marks) Wire.Send(m.C, Wire.KMarks, MarksBody());
                return;
            }
            if (m.Kind == Wire.KHit)
            {
                float last;
                if (hitRate.TryGetValue(m.C, out last) && now - last < 0.25f) return;
                hitRate[m.C] = now;
                var p = m.Body.Split(','); float[] f;
                if (p.Length < 5 || !Wire.Floats(p, 0, 4, out f)) return;
                var at = new Vector3(f[0], f[1], f[2]);
                if ((at - (Brain.Pos + Vector3.up)).sqrMagnitude > 3f * 3f) return;
                PlayerController by = null;
                try { by = m.C.Player != null ? m.C.Player.PlayerController : null; } catch { }
                bool arrow = p[4] == "1";
                if (!arrow && (by == null || (by.Head.position - at).sqrMagnitude > 3.5f * 3.5f)) return; // melee must be in reach
                Brain.Hit(f[3], arrow, by, now);
            }
        }

        static void Broadcast(uint kind, string body)
        {
            List<Connection> dead = null;
            foreach (var c in modded)
            {
                bool gone;
                try { gone = c == null || c.IsDisposed; } catch { gone = true; }
                if (gone) (dead = dead ?? new List<Connection>()).Add(c);
                else Wire.Send(c, kind, body);
            }
            if (dead != null) foreach (var c in dead) { modded.Remove(c); hitRate.Remove(c); }
        }

        static void Say(string text) { Main.Log.Msg(text); Broadcast(Wire.KSay, text); }

        // ---------- caught ----------
        static void ThrowOut(PlayerController pc, string who)
        {
            var exit = Exit();
            try { pc.LocomotionController.MoveTo(exit, LocomotionFunction.Reposition); }
            catch (Exception ex) { Main.Log.Warning("Township Hermit: couldn't move " + who + ": " + ex.Message); }
            string[] lines = { "The Hermit threw " + who + " out of his house!", "\"And stay out!\" The Hermit threw " + who + " out.", "The Hermit caught " + who + " and tossed them outside.", "\"Not in MY house!\" " + who + " was thrown out." };
            Say(lines[rng.Next(lines.Length)]);
        }

        // ---------- the strongbox ----------
        static void KeepChest(float now)
        {
            if (!Config.HasChest.Value || chestUp || now < nextChestTry) return;
            nextChestTry = now + 5f;
            var prefab = FindPrefab("Storage_Chest", 63826);
            if (prefab == null) { nextChestTry = now + 600f; return; }
            var pos = new Vector3(Config.ChestX.Value, Config.ChestY.Value, Config.ChestZ.Value);
            chest = SpawnAt(prefab, pos, Quaternion.Euler(0f, Config.ChestYaw.Value, 0f), SaveMode.Ignore);
            if (!ReferenceEquals(chest, null)) { chestUp = true; Main.Log.Msg("The Hermit's strongbox stands at " + Wire.V(pos)); }
            else nextChestTry = now + 30f;
        }

        static void RemoveChest()
        {
            if (chest != null) { try { chest.Spawner.Destroy(chest); } catch { } }
            chest = null; chestUp = false;
        }

        static Vector3 ChestPos() { return chest != null ? chest.transform.position : new Vector3(Config.ChestX.Value, Config.ChestY.Value, Config.ChestZ.Value); }

        // stand with your head by the strongbox for a few seconds without him after you, and it's yours
        static void CheckRaid(float now)
        {
            if (!Config.HasChest.Value || !Brain.Present || now < raidReadyAt) { raider = ""; return; }
            var cp = ChestPos() + Vector3.up * 0.5f;
            string who = ""; Player whoP = null;
            foreach (var ip in Player.AllPlayers)
            {
                var p = ip as Player;
                if (p == null || p.PlayerController == null || p.PlayerController.Head == null) continue;
                if ((p.PlayerController.Head.position - cp).magnitude < 1.4f) { who = PlayerName(p); whoP = p; break; }
            }
            if (who.Length == 0 || who == Brain.TargetName) { raider = ""; return; }
            if (who != raider) { raider = who; raidSince = now; Wire.Send(ConnOf(whoP), Wire.KAct, "picking,"); return; }
            if (now - raidSince < 2.5f) return;
            raider = ""; raidReadyAt = now + Config.RaidMinutes.Value * 60f;
            var coin = FindPrefab("GoldCoin", 61648);
            var at = cp + Vector3.up * 0.6f;
            if (coin != null) for (int i = 0; i < Config.RaidCoins.Value; i++) SpawnItem(coin, at);
            string[] loot = { "Gold_Ingot", "Silver_Ingot", "Crystal_Gem_Blue", "Mythril_Ingot", "Iron_Ingot" };
            uint[] hash = { 30092, 23528, 8002, 24774, 23012 };
            int k = rng.Next(loot.Length);
            var pf = FindPrefab(loot[k], hash[k]); if (pf != null) SpawnItem(pf, at);
            Say(who + " raided the Hermit's strongbox!");
            Broadcast(Wire.KAct, "raided," + Wire.Clean(who).Replace(",", " "));
            Brain.Hear(cp, now, "strongbox");
        }

        static Connection ConnOf(Player p)
        {
            foreach (var c in modded) { try { if (c.Player == p) return c; } catch { } }
            return null;
        }

        // ---------- the house (saved in MelonPreferences) ----------
        static Vector3 Home() { return new Vector3(Config.HomeX.Value, Config.HomeY.Value, Config.HomeZ.Value); }

        static Vector3 Exit()
        {
            if (Config.HasExit.Value) return new Vector3(Config.ExitX.Value, Config.ExitY.Value, Config.ExitZ.Value);
            var h = Home(); var p = h + new Vector3(0f, 0f, Config.HouseRadius.Value * 0.5f);
            p.y = GroundFromSky(p, h.y); return p + Vector3.up * 0.2f;
        }

        static void LoadHouse()
        {
            Brain.Home = Home();
            Brain.Spots.Clear();
            foreach (var s in Config.Points.Value.Split(';')) { float[] f; if (Wire.Floats(s.Split(','), 0, 3, out f)) Brain.Spots.Add(new Spot { Pos = new Vector3(f[0], f[1], f[2]) }); }
            foreach (var s in Config.Chores.Value.Split(';')) { float[] f; if (Wire.Floats(s.Split(','), 0, 5, out f)) Brain.Spots.Add(new Spot { Pos = new Vector3(f[0], f[1], f[2]), Yaw = f[3], Kind = Mathf.Clamp((int)f[4], 0, 4) }); }
            Brain.GraphChanged();
            Main.Log.Msg("Township Hermit: " + (Config.HasHome.Value ? "house at " + Wire.V(Home()) + " with " + Brain.Spots.Count + " spots" : "no house yet (hermit home <player>)"));
        }

        static void SaveHouse()
        {
            var pts = new StringBuilder(); var ch = new StringBuilder();
            foreach (var s in Brain.Spots)
            {
                var sb = s.Kind < 0 ? pts : ch;
                if (sb.Length > 0) sb.Append(';');
                sb.Append(Wire.V(s.Pos));
                if (s.Kind >= 0) sb.Append(',').Append(Wire.F(s.Yaw)).Append(',').Append(s.Kind);
            }
            Config.Points.Value = pts.ToString(); Config.Chores.Value = ch.ToString(); Config.Save();
            Brain.GraphChanged();
            if (marks) Broadcast(Wire.KMarks, MarksBody());
        }

        static string MarksBody()
        {
            // up to ~25 spots fit in one message: x,y,z,kind;...
            var sb = new StringBuilder();
            int n = 0;
            foreach (var s in Brain.Spots) { if (n++ >= 25) break; if (sb.Length > 0) sb.Append(';'); sb.Append(Wire.V(s.Pos)).Append(',').Append(s.Kind); }
            return sb.Length == 0 ? "none" : sb.ToString();
        }

        static Vector3 Feet(Player p) { return p.PlayerController.PlayerFeetPosition; }
        static float FacingYaw(Player p) { var f = p.PlayerController.Head.forward; f.y = 0f; if (f.sqrMagnitude < 0.01f) f = Vector3.forward; return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }

        // ---------- console commands (posted to the main thread) ----------
        public static void Post(Action a) { lock (posted) posted.Enqueue(a); }

        public static void CommandHome(Player p)
        {
            Post(() =>
            {
                var at = Feet(p);
                Config.HomeX.Value = at.x; Config.HomeY.Value = at.y; Config.HomeZ.Value = at.z; Config.HasHome.Value = true; Config.Save();
                Brain.Home = at;
                if (Brain.Present) Brain.Vanish();
                Brain.Appear(at, Now());
            });
        }

        public static void CommandPoint(Player p) { Post(() => { Brain.Spots.Add(new Spot { Pos = Feet(p) }); SaveHouse(); }); }

        public static void CommandChore(Player p, ChoreKind k) { Post(() => { Brain.Spots.Add(new Spot { Pos = Feet(p), Yaw = FacingYaw(p), Kind = (int)k }); SaveHouse(); }); }

        public static void CommandUndo() { Post(() => { if (Brain.Spots.Count > 0) { Brain.Spots.RemoveAt(Brain.Spots.Count - 1); Brain.Calm(Now()); SaveHouse(); } }); }

        public static void CommandClear() { Post(() => { Brain.Spots.Clear(); Brain.Calm(Now()); SaveHouse(); }); }

        public static void CommandChest(Player p)
        {
            Post(() =>
            {
                var head = p.PlayerController.Head; var f = head.forward; f.y = 0f; if (f.sqrMagnitude < 0.01f) f = Vector3.forward; f.Normalize();
                var at = Feet(p) + f * 1.3f; at.y = Brain.Ground(at, Feet(p).y);
                Config.ChestX.Value = at.x; Config.ChestY.Value = at.y; Config.ChestZ.Value = at.z;
                Config.ChestYaw.Value = Mathf.Atan2(-f.x, -f.z) * Mathf.Rad2Deg; Config.HasChest.Value = true; Config.Save();
                RemoveChest(); nextChestTry = 0f; raidReadyAt = 0f;
            });
        }

        public static void CommandNoChest() { Post(() => { Config.HasChest.Value = false; Config.Save(); RemoveChest(); }); }

        public static void CommandExit(Player p) { Post(() => { var at = Feet(p); Config.ExitX.Value = at.x; Config.ExitY.Value = at.y + 0.1f; Config.ExitZ.Value = at.z; Config.HasExit.Value = true; Config.Save(); }); }

        public static void CommandEnable(bool on) { Post(() => { Config.Enabled.Value = on; Config.Save(); }); }

        public static void CommandCalm() { Post(() => Brain.Calm(Now())); }

        public static void CommandRaidReady() { Post(() => raidReadyAt = 0f); }

        public static void CommandMarks(bool on) { Post(() => { marks = on; Broadcast(Wire.KMarks, on ? MarksBody() : "none"); }); }

        public static string Status()
        {
            if (!Config.HasHome.Value) return "No house yet. Stand in a house and run: hermit home <player>";
            int chores = 0; foreach (var s in Brain.Spots) if (s.Kind >= 0) chores++;
            float left = raidReadyAt - Now();
            return "Hermit: " + (Config.Enabled.Value ? Brain.Describe() : "switched off") +
                   " | house " + Wire.V(Home()) + ", " + (Brain.Spots.Count - chores) + " spots, " + chores + " chores" +
                   " | strongbox: " + (Config.HasChest.Value ? (left > 0f ? "raided, ready in " + Mathf.CeilToInt(left / 60f) + " min" : "full") : "none") +
                   " | players thrown out: " + Brain.Catches;
        }

        // ---------- game helpers ----------
        static readonly Dictionary<string, NetworkPrefab> prefabCache = new Dictionary<string, NetworkPrefab>(StringComparer.OrdinalIgnoreCase);

        static NetworkPrefab FindPrefab(string name, uint hash)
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
            else Main.Log.Warning("Township Hermit: no prefab called " + name);
            return found;
        }

        static NetworkEntity SpawnAt(NetworkPrefab prefab, Vector3 pos, Quaternion rot, SaveMode mode)
        {
            try
            {
                var chunk = LocationChunkHelper.GetBestContaining(pos);
                return SpawnHelper.Spawn(prefab, SpawnData.Default, chunk, ent =>
                {
                    ent.transform.position = pos; ent.transform.rotation = rot;
                    try { ent.Prefab.SaveMode = mode; } catch { }
                });
            }
            catch (Exception ex) { Main.Log.Warning("Township Hermit: couldn't spawn " + prefab.name + ": " + ex.Message); return null; }
        }

        static void SpawnItem(NetworkPrefab prefab, Vector3 at)
        {
            var off = new Vector3((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() * 0.3f, (float)rng.NextDouble() - 0.5f) * 0.5f;
            var e = SpawnAt(prefab, at + off, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), SaveMode.Base);
            if (e == null) return;
            try { var rb = e.GetComponentInChildren<Rigidbody>(); if (rb != null) rb.AddForce(new Vector3(off.x * 3f, 2f, off.z * 3f), ForceMode.VelocityChange); } catch { }
        }

        static float GroundFromSky(Vector3 p, float fallback)
        {
            RaycastHit hit;
            if (Physics.Raycast(p + Vector3.up * 60f, Vector3.down, out hit, 400f, -1, QueryTriggerInteraction.Ignore)) return hit.point.y;
            return fallback;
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
    }
}
