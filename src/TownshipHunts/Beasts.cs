// Township Hunts' own monsters: run on the server, drawn by every player's game.
//   Bramblehorn  - a great bark-and-moss beast with branching horns. Charges, then stands winded.
//   Shalecrawler - a slate-shelled crawler with blue crystals on its back. Armoured; snaps and slams.
//   Gloomstalker - a lean shadow-hound with phantom-blue markings. Circles, leaps, backs off.
using System;
using System.Collections.Generic;
using UnityEngine;
using Random = System.Random;

namespace TownshipHunts
{
    public enum BeastKind { Bramblehorn = 0, Shalecrawler = 1, Gloomstalker = 2 }

    // Numbers shared by both halves.
    public sealed class BeastStats
    {
        public float Health, Walk, Run, TurnRate, Reach, BiteBars, Sight, Armour;
        public static readonly BeastStats[] Of =
        {
            new BeastStats { Health = 420f, Walk = 1.6f, Run = 5.2f, TurnRate = 110f, Reach = 3.0f, BiteBars = 0.45f, Sight = 40f, Armour = 1f },
            new BeastStats { Health = 380f, Walk = 1.2f, Run = 3.8f, TurnRate = 140f, Reach = 2.8f, BiteBars = 0.4f,  Sight = 30f, Armour = 0.6f },
            new BeastStats { Health = 230f, Walk = 2.2f, Run = 7.0f, TurnRate = 220f, Reach = 2.0f, BiteBars = 0.3f,  Sight = 45f, Armour = 1f },
        };
    }

    public enum BeastPhase { Idle = 0, Move = 1, Attack = 2, Special = 3, Dead = 4, Winded = 5, Windup = 6 }

    public static class BeastServer
    {
        public sealed class Beast
        {
            public int Id; public BeastKind Kind; public BeastStats S;
            public Vector3 Pos, Home, Goal; public float Yaw, Speed;
            public BeastPhase Phase; public float PhaseUntil, PhaseStart;
            public float Hp, MaxHp;
            public PlayerController Target; public float LastSeen, NextLook, NextAttack, NextSpecial, NextWander;
            public Vector3 LeapFrom, LeapTo; public bool HitDone;
            public float DeadAt; public bool Reported;
        }

        public static readonly List<Beast> All = new List<Beast>();
        static int nextId = 1;
        static readonly Random rng = new Random();
        static readonly List<PlayerController> players = new List<PlayerController>();
        public static Action<Beast> Died;               // set by ServerHalf
        public static Action<uint, string> Broadcast;   // set by ServerHalf

        static float Rand(float a, float b) { return a + (float)rng.NextDouble() * (b - a); }

        public static Beast Spawn(BeastKind kind, Vector3 at, float healthTimes)
        {
            var s = BeastStats.Of[(int)kind];
            var b = new Beast { Id = nextId++, Kind = kind, S = s, Pos = at, Home = at, Goal = at, Yaw = Rand(0f, 360f) };
            b.MaxHp = b.Hp = s.Health * Mathf.Max(0.1f, healthTimes);
            b.Pos.y = Ground(at, at.y);
            All.Add(b);
            Main.Log.Msg(kind + " " + b.Id + " appeared at " + Wire.V(b.Pos));
            return b;
        }

        public static void Remove(Beast b)
        {
            All.Remove(b);
            if (Broadcast != null) Broadcast(Wire.KBeastGone, b.Id.ToString());
        }

        public static void Kill(Beast b, float now) { b.Hp = 0f; Die(b, now); }

        public static string StateOf(Beast b)
        {
            return b.Id + "," + (int)b.Kind + "," + Wire.V(b.Pos) + "," + Wire.F(b.Yaw) + "," + (int)b.Phase + "," + Wire.F(b.Hp / b.MaxHp) + "," + Wire.F(b.Speed);
        }

        public static void Tick(float now, float dt)
        {
            if (All.Count == 0) return;
            players.Clear();
            foreach (var ip in Player.AllPlayers)
            {
                var p = ip as Player;
                if (p != null && p.PlayerController != null && p.PlayerController.Health != null) players.Add(p.PlayerController);
            }
            for (int i = All.Count - 1; i >= 0; i--)
            {
                var b = All[i];
                if (b.Phase == BeastPhase.Dead) { if (now - b.DeadAt > 90f) Remove(b); continue; }
                Think(b, now, Mathf.Min(dt, 0.1f));
            }
        }

        // ---------- senses ----------

        static Vector3 Eyes(Beast b) { return b.Pos + Vector3.up * (b.Kind == BeastKind.Shalecrawler ? 1.4f : 2.1f) + Fwd(b) * 1.2f; }
        static Vector3 Fwd(Beast b) { float r = b.Yaw * Mathf.Deg2Rad; return new Vector3(Mathf.Sin(r), 0f, Mathf.Cos(r)); }
        static Vector3 Head(PlayerController pc) { return pc.Head != null ? pc.Head.position : pc.transform.position + Vector3.up * 1.6f; }
        static bool Alive(PlayerController pc) { return pc != null && pc.Health != null && pc.Health.Health > 0f; }

        static bool CanSee(Beast b, PlayerController pc)
        {
            if (!Alive(pc)) return false;
            var eye = Eyes(b); var h = Head(pc);
            var to = h - eye; float d = to.magnitude;
            if (d > b.S.Sight) return false;
            var flat = new Vector3(to.x, 0f, to.z);
            if (d > 6f && Vector3.Angle(Fwd(b), flat) > 75f) return false;
            RaycastHit hit;
            if (Physics.Raycast(eye, to / d, out hit, d - 0.4f, -1, QueryTriggerInteraction.Ignore))
                return hit.transform != null && hit.transform.IsChildOf(pc.transform.root);
            return true;
        }

        // ---------- behaviour ----------

        static void Enter(Beast b, BeastPhase p, float now, float secs) { b.Phase = p; b.PhaseStart = now; b.PhaseUntil = now + secs; b.HitDone = false; }

        static void Think(Beast b, float now, float dt)
        {
            // who to hunt
            if (now >= b.NextLook)
            {
                b.NextLook = now + 0.3f;
                if (b.Target != null && CanSee(b, b.Target)) b.LastSeen = now;
                else
                {
                    PlayerController best = null; float bd = float.MaxValue;
                    foreach (var pc in players)
                    {
                        float d = (pc.transform.position - b.Pos).sqrMagnitude;
                        if (d < bd && CanSee(b, pc)) { bd = d; best = pc; }
                    }
                    if (best != null) { if (b.Target == null) Roar(b); b.Target = best; b.LastSeen = now; }
                }
                if (b.Target != null && (!Alive(b.Target) || now - b.LastSeen > 10f || (b.Target.transform.position - b.Home).magnitude > 110f)) b.Target = null;
            }

            switch (b.Phase)
            {
                case BeastPhase.Windup:
                    Face(b, TargetPos(b), dt, b.S.TurnRate * 0.6f);
                    b.Speed = 0f;
                    if (now >= b.PhaseUntil) StartSpecial(b, now);
                    return;
                case BeastPhase.Special: Special(b, now, dt); return;
                case BeastPhase.Attack:
                    b.Speed = 0f;
                    Face(b, TargetPos(b), dt, b.S.TurnRate * 0.5f);
                    if (!b.HitDone && now - b.PhaseStart > 0.45f)
                    {
                        b.HitDone = true;
                        if (b.Kind == BeastKind.Shalecrawler && b.Speed == 0f && rng.NextDouble() < 0.35) HurtAround(b, b.Pos, 4f, 0.35f);
                        else HurtFront(b, b.S.Reach + 0.6f, b.S.BiteBars);
                    }
                    if (now >= b.PhaseUntil) Enter(b, BeastPhase.Move, now, 0f);
                    return;
                case BeastPhase.Winded:
                    b.Speed = Mathf.MoveTowards(b.Speed, 0f, dt * 6f);
                    Step(b, dt);
                    if (now >= b.PhaseUntil) Enter(b, BeastPhase.Move, now, 0f);
                    return;
            }

            if (b.Target == null)
            {
                // wander near home
                if (now >= b.NextWander || (b.Goal - b.Pos).sqrMagnitude < 2f)
                {
                    b.NextWander = now + Rand(6f, 14f);
                    float a = Rand(0f, Mathf.PI * 2f), r = Rand(3f, 16f);
                    b.Goal = b.Home + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
                }
                bool idle = (b.Goal - b.Pos).sqrMagnitude < 2f || now < b.NextWander - 9f;
                Walk(b, b.Goal, idle ? 0f : b.S.Walk, dt);
                b.Phase = b.Speed > 0.2f ? BeastPhase.Move : BeastPhase.Idle;
                return;
            }

            var tp = TargetPos(b);
            float dist = Flat(tp - b.Pos).magnitude;
            if (dist <= b.S.Reach && now >= b.NextAttack && InFront(b, tp, 50f))
            {
                b.NextAttack = now + Rand(1.2f, 1.8f);
                Enter(b, BeastPhase.Attack, now, 1.0f);
                if (Broadcast != null) Broadcast(Wire.KBeastAct, b.Id + ",attack");
                return;
            }
            if (now >= b.NextSpecial && WantsSpecial(b, dist))
            {
                Enter(b, BeastPhase.Windup, now, b.Kind == BeastKind.Bramblehorn ? 0.9f : b.Kind == BeastKind.Gloomstalker ? 0.45f : 0.9f);
                if (Broadcast != null) Broadcast(Wire.KBeastAct, b.Id + ",windup");
                return;
            }
            // Gloomstalkers circle instead of walking straight in
            var goal = tp;
            if (b.Kind == BeastKind.Gloomstalker && dist > 4f && now < b.NextSpecial)
            {
                var side = Vector3.Cross(Vector3.up, Flat(tp - b.Pos).normalized) * (b.Id % 2 == 0 ? 1f : -1f);
                goal = tp + side * 6f;
            }
            Walk(b, goal, dist > b.S.Reach * 0.8f ? b.S.Run : 0f, dt);
            b.Phase = BeastPhase.Move;
        }

        static bool WantsSpecial(Beast b, float dist)
        {
            switch (b.Kind)
            {
                case BeastKind.Bramblehorn: return dist > 7f && dist < 22f;
                case BeastKind.Gloomstalker: return dist > 3.5f && dist < 9f;
                default: return dist < 4.5f && rng.NextDouble() < 0.5;
            }
        }

        static void StartSpecial(Beast b, float now)
        {
            var tp = TargetPos(b);
            b.LeapFrom = b.Pos;
            switch (b.Kind)
            {
                case BeastKind.Bramblehorn: Enter(b, BeastPhase.Special, now, 1.7f); b.Speed = 0f; break;
                case BeastKind.Gloomstalker:
                    var to = Flat(tp - b.Pos); float d = Mathf.Min(to.magnitude, 8f);
                    b.LeapTo = b.Pos + to.normalized * Mathf.Max(0f, d - 1f);
                    b.LeapTo.y = Ground(b.LeapTo, b.Pos.y);
                    Enter(b, BeastPhase.Special, now, 0.65f); break;
                default: Enter(b, BeastPhase.Special, now, 0.5f); break; // slam
            }
            if (Broadcast != null) Broadcast(Wire.KBeastAct, b.Id + ",special");
            b.NextSpecial = now + (b.Kind == BeastKind.Bramblehorn ? Rand(7f, 11f) : b.Kind == BeastKind.Gloomstalker ? Rand(4f, 7f) : Rand(6f, 9f));
        }

        static void Special(Beast b, float now, float dt)
        {
            float t = now - b.PhaseStart;
            switch (b.Kind)
            {
                case BeastKind.Bramblehorn: // straight charge
                    b.Speed = Mathf.MoveTowards(b.Speed, 13f, dt * 30f);
                    Step(b, dt);
                    if (!b.HitDone && HurtAround(b, b.Pos + Fwd(b) * 1.8f, 2.4f, 0.6f)) b.HitDone = true;
                    if (now >= b.PhaseUntil || Blocked(b)) { Enter(b, BeastPhase.Winded, now, 2.2f); if (Broadcast != null) Broadcast(Wire.KBeastAct, b.Id + ",winded"); }
                    break;
                case BeastKind.Gloomstalker: // leap
                    float k = Mathf.Clamp01(t / 0.65f);
                    var p = Vector3.Lerp(b.LeapFrom, b.LeapTo, k);
                    p.y = Mathf.Lerp(b.LeapFrom.y, b.LeapTo.y, k) + Mathf.Sin(k * Mathf.PI) * 2.2f;
                    b.Pos = p; b.Speed = 10f;
                    if (!b.HitDone && k > 0.8f && HurtAround(b, b.Pos, 2.2f, 0.45f)) b.HitDone = true;
                    if (k >= 1f)
                    {
                        b.Pos.y = Ground(b.Pos, b.Pos.y);
                        // back off for a moment
                        var away = Flat(b.Pos - TargetPos(b)).normalized;
                        b.Goal = b.Pos + away * 7f;
                        Enter(b, BeastPhase.Winded, now, 1.2f); b.Speed = 4f;
                        b.Yaw = Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg;
                    }
                    break;
                default: // crystal slam
                    b.Speed = 0f;
                    if (!b.HitDone && t > 0.25f) { b.HitDone = true; HurtAround(b, b.Pos, 4.5f, 0.35f); }
                    if (now >= b.PhaseUntil) Enter(b, BeastPhase.Winded, now, 0.8f);
                    break;
            }
        }

        static void Roar(Beast b) { if (Broadcast != null) Broadcast(Wire.KBeastAct, b.Id + ",roar"); }

        // ---------- hits ----------

        public static void TakeHit(Beast b, Vector3 at, float speed, bool arrow, PlayerController by, float now, float mult = 1f)
        {
            if (b.Phase == BeastPhase.Dead) return;
            if ((at - (b.Pos + Vector3.up)).sqrMagnitude > 7f * 7f) return;
            float dmg;
            if (arrow) dmg = 8f;
            else
            {
                if (by == null || (by.PlayerFeetPosition - at).sqrMagnitude > 4.5f * 4.5f) return;
                dmg = Mathf.Clamp(speed * 1.5f, 3f, 12f) * Mathf.Clamp(mult, 0.5f, 1.75f);
            }
            dmg *= b.S.Armour;
            if (b.Phase == BeastPhase.Winded) dmg *= 1.5f;   // punish it while it's winded
            b.Hp -= dmg;
            if (b.Target == null && by != null) { b.Target = by; b.LastSeen = now; Roar(b); }
            if (Broadcast != null) Broadcast(Wire.KBeastAct, b.Id + ",hurt");
            if (b.Hp <= 0f) Die(b, now);
        }

        // straight damage that ignores reach checks (a Heat Burst)
        public static void Blast(Beast b, float dmg, PlayerController by, float now)
        {
            if (b.Phase == BeastPhase.Dead) return;
            b.Hp -= dmg * b.S.Armour;
            if (b.Target == null && by != null) { b.Target = by; b.LastSeen = now; }
            if (Broadcast != null) Broadcast(Wire.KBeastAct, b.Id + ",hurt");
            if (b.Hp <= 0f) Die(b, now);
        }

        static void Die(Beast b, float now)
        {
            if (b.Phase == BeastPhase.Dead) return;
            Enter(b, BeastPhase.Dead, now, 0f);
            b.Speed = 0f; b.DeadAt = now; b.Target = null;
            if (Broadcast != null) { Broadcast(Wire.KBeast, StateOf(b)); Broadcast(Wire.KBeastAct, b.Id + ",die"); }
            Main.Log.Msg(b.Kind + " " + b.Id + " was slain");
            if (Died != null) Died(b);
        }

        static bool HurtFront(Beast b, float range, float bars)
        {
            bool any = false;
            foreach (var pc in players)
            {
                var to = Flat(pc.transform.position - b.Pos);
                if (to.magnitude <= range && Vector3.Angle(Fwd(b), to) < 70f) { Hurt(pc, bars); any = true; }
            }
            return any;
        }

        static bool HurtAround(Beast b, Vector3 at, float range, float bars)
        {
            bool any = false;
            foreach (var pc in players)
                if (Flat(pc.transform.position - at).magnitude <= range && Mathf.Abs(pc.transform.position.y - at.y) < 3f) { Hurt(pc, bars); any = true; }
            return any;
        }

        static void Hurt(PlayerController pc, float bars)
        {
            try { if (Alive(pc) && bars > 0f) pc.Health.ReceiveDamage(bars, 0f, null); } catch { }
        }

        // ---------- moving ----------

        static Vector3 TargetPos(Beast b) { return b.Target != null ? b.Target.transform.position : b.Goal; }
        static Vector3 Flat(Vector3 v) { v.y = 0f; return v; }
        static bool InFront(Beast b, Vector3 p, float deg) { return Vector3.Angle(Fwd(b), Flat(p - b.Pos)) < deg; }

        static void Face(Beast b, Vector3 at, float dt, float rate)
        {
            var to = Flat(at - b.Pos);
            if (to.sqrMagnitude < 0.01f) return;
            float want = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            b.Yaw = Mathf.MoveTowardsAngle(b.Yaw, want, rate * dt);
        }

        static void Walk(Beast b, Vector3 goal, float speed, float dt)
        {
            Face(b, goal, dt, b.S.TurnRate);
            float turnSlow = Mathf.Clamp01(1f - Vector3.Angle(Fwd(b), Flat(goal - b.Pos)) / 120f);
            b.Speed = Mathf.MoveTowards(b.Speed, speed * (0.3f + 0.7f * turnSlow), dt * 8f);
            // stay near home
            if ((b.Pos - b.Home).magnitude > 100f) b.Target = null;
            Step(b, dt);
        }

        static void Step(Beast b, float dt)
        {
            if (b.Speed <= 0.01f) return;
            var next = b.Pos + Fwd(b) * b.Speed * dt;
            float g = Ground(next, float.NaN);
            if (float.IsNaN(g)) { b.Speed = 0f; return; }
            if (g - b.Pos.y > 1.2f) { b.Speed = 0f; return; } // a wall or cliff
            next.y = Mathf.Lerp(b.Pos.y, g, 0.5f);
            if (Mathf.Abs(next.y - g) > 0.3f) next.y = g;
            b.Pos = next;
        }

        static bool Blocked(Beast b)
        {
            var from = b.Pos + Vector3.up * 1.2f;
            RaycastHit hit;
            return Physics.Raycast(from, Fwd(b), out hit, 2.2f, -1, QueryTriggerInteraction.Ignore) && hit.collider.attachedRigidbody == null && Vector3.Angle(hit.normal, Vector3.up) > 50f;
        }

        public static float Ground(Vector3 p, float fallback)
        {
            RaycastHit hit;
            var from = p + Vector3.up * 3f;
            // first try just above, so it walks under trees and through caves
            if (Physics.Raycast(from, Vector3.down, out hit, 8f, -1, QueryTriggerInteraction.Ignore) && hit.collider.attachedRigidbody == null) return hit.point.y;
            if (Physics.Raycast(p + Vector3.up * 60f, Vector3.down, out hit, 200f, -1, QueryTriggerInteraction.Ignore)) return hit.point.y;
            return fallback;
        }
    }
}
