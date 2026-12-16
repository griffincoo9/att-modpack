// Bow skills for every bow in the game (Township Hunts' own designs):
//   Steady Draw - hold a full draw to charge through three stages; the arrow tip glows brighter and hits harder.
//   Fan Shot    - let go at stage 2 for three arrows in a fan, at stage 3 for five.
//   Skyfall     - a stage 3 shot aimed high calls a rain of arrows down where it lands.
//   Follow-through - nock again within 2 s of a stage 3 shot and the next draw starts at stage 2.
// The extra arrows are copies the server makes; they fade after a few seconds so they can't be farmed.
using System;
using System.Collections.Generic;
using Alta.Networking;
using UnityEngine;

namespace TownshipHunts
{
    public static class BowSkills
    {
        public const float Stage2At = 0.7f, Stage3At = 1.5f;
        public static readonly float[] DamageAt = { 1f, 1f, 1.25f, 1.5f };

        // ---------------- client ----------------
        sealed class Draw { public BowString S; public float FullSince = -1f; public int Stage; public GameObject Glow; public Light Light; public HingeVoice Voice; public float CarryUntil; }
        static readonly Dictionary<BowString, Draw> draws = new Dictionary<BowString, Draw>();
        static float nextScan;
        static Material glowMat;

        public static void ClientTick()
        {
            float now = Time.time;
            if (now >= nextScan)
            {
                nextScan = now + 1f;
                foreach (var s in UnityEngine.Object.FindObjectsOfType<BowString>())
                {
                    if (s == null || draws.ContainsKey(s)) continue;
                    var d = new Draw { S = s };
                    draws[s] = d;
                    s.OnUpdatedStringPull += pull => Pulled(d, pull);
                    s.OnShootingEntity += (bs, entity, velocity) => Shot(d, entity, velocity);
                }
                var dead = new List<BowString>();
                foreach (var kv in draws) if (kv.Key == null) dead.Add(kv.Key);
                foreach (var k in dead) { var d = draws[k]; if (d.Glow != null) UnityEngine.Object.Destroy(d.Glow); draws.Remove(k); }
            }
            foreach (var d in draws.Values) Show(d, now);
        }

        static bool HeldLocally(BowString s)
        {
            try
            {
                foreach (var pk in s.GetComponentsInParent<Pickup>(true))
                    if (pk != null && pk.Interactors != null) foreach (var it in pk.Interactors) if (it != null && it.IsLocal) return true;
                foreach (var pk in s.GetComponentsInChildren<Pickup>(true))
                    if (pk != null && pk.Interactors != null) foreach (var it in pk.Interactors) if (it != null && it.IsLocal) return true;
            }
            catch { }
            return false;
        }

        static void Pulled(Draw d, float pull)
        {
            if (d.S == null || !HeldLocally(d.S)) return;
            float now = Time.time;
            if (pull >= 0.95f)
            {
                if (d.FullSince < 0f) d.FullSince = now - (now < d.CarryUntil ? Stage2At : 0f);
                int stage = now - d.FullSince >= Stage3At ? 3 : now - d.FullSince >= Stage2At ? 2 : 1;
                if (stage > d.Stage)
                {
                    d.Stage = stage;
                    if (stage >= 2)
                    {
                        Buzz(d.S, stage == 3 ? 0.6f : 0.35f);
                        if (d.Voice == null) d.Voice = new HingeVoice(d.S.gameObject);
                        d.Voice.Play(stage == 3 ? HingeSynth.Full : HingeSynth.Fill, stage == 3 ? 0.6f : 0.5f, stage == 3 ? 1.2f : 1.4f);
                    }
                }
            }
            else if (pull < 0.5f) { d.FullSince = -1f; d.Stage = 0; }
        }

        static void Shot(Draw d, NetworkEntity entity, Vector3 velocity)
        {
            if (d.S == null || entity == null || d.Stage < 1) { Reset(d); return; }
            int stage = Mathf.Clamp(d.Stage, 1, 3);
            float mult = DamageAt[stage];
            try { var arrow = entity.GetComponent<Arrow>(); if (arrow != null && arrow.ImpactTool != null) arrow.ImpactTool.OneOffMultiplier = mult; } catch { }
            if (stage >= 2) ClientHalf.SendBowShot(entity.Identifier, stage, velocity);
            if (stage == 3) d.CarryUntil = Time.time + 2f;
            Reset(d);
        }

        static void Reset(Draw d) { d.FullSince = -1f; d.Stage = 0; }

        static void Show(Draw d, float now)
        {
            Transform tip = null;
            try
            {
                if (d.S != null && d.Stage >= 2 && d.S.StringDock != null && d.S.StringDock.DockedPickup != null)
                {
                    var arrow = d.S.StringDock.DockedPickup.GetComponent<Arrow>();
                    tip = arrow != null && arrow.ArrowTip != null ? arrow.ArrowTip.transform : d.S.StringDock.DockedPickup.transform;
                }
            }
            catch { }
            if (tip == null) { if (d.Glow != null) d.Glow.SetActive(false); return; }
            if (d.Glow == null)
            {
                if (glowMat == null) glowMat = new Material(Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Color")) { color = new Color(1f, 0.75f, 0.35f) };
                d.Glow = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                UnityEngine.Object.Destroy(d.Glow.GetComponent<Collider>());
                d.Glow.GetComponent<Renderer>().sharedMaterial = glowMat;
                d.Light = d.Glow.AddComponent<Light>();
                d.Light.type = LightType.Point; d.Light.shadows = LightShadows.None; d.Light.color = new Color(1f, 0.7f, 0.3f);
            }
            d.Glow.SetActive(true);
            d.Glow.transform.position = tip.position;
            float pulse = 1f + Mathf.Sin(now * (d.Stage == 3 ? 14f : 8f)) * 0.15f;
            d.Glow.transform.localScale = Vector3.one * (d.Stage == 3 ? 0.06f : 0.035f) * pulse;
            d.Light.range = d.Stage == 3 ? 1.6f : 0.9f; d.Light.intensity = (d.Stage == 3 ? 2.5f : 1.2f) * pulse;
        }

        static void Buzz(BowString s, float strength)
        {
            try
            {
                foreach (var pk in s.GetComponentsInParent<Pickup>(true))
                    if (pk.Interactors != null) foreach (var it in pk.Interactors)
                        if (it != null && it.IsLocal && it.Controller != null) it.Controller.TriggerHaptic(strength, 0.08f, 120f);
            }
            catch { }
        }

        // ---------------- server ----------------
        sealed class Volley { public NetworkEntity Arrow; public float Started; public int Stage; }
        sealed class Temp { public NetworkEntity E; public float Until; }
        static readonly List<Volley> volleys = new List<Volley>();
        static readonly List<Temp> temps = new List<Temp>();
        static readonly System.Random rng = new System.Random();

        public static void ServerShot(NetworkEntity arrowEntity, PlayerController by, int stage, Vector3 velocity)
        {
            if (arrowEntity == null || by == null) return;
            if ((arrowEntity.transform.position - by.transform.position).magnitude > 40f) return;
            stage = Mathf.Clamp(stage, 1, 3);
            float mult = DamageAt[stage];
            var arrow = arrowEntity.GetComponent<Arrow>();
            try { if (arrow != null && arrow.ImpactTool != null) arrow.ImpactTool.OneOffMultiplier = mult; } catch { }
            if (velocity.magnitude > 150f || velocity.magnitude < 1f) return;
            Vector3 from = by.transform.position + Vector3.up * 1.5f + velocity.normalized * 0.8f;
            try { var head = by.Head; if (head != null) from = head.position + velocity.normalized * 0.8f; } catch { }

            // Fan Shot
            float[] spread = stage == 3 ? new[] { -10f, -5f, 5f, 10f } : new[] { -7f, 7f };
            var up = Vector3.up;
            foreach (float deg in spread)
            {
                var v = Quaternion.AngleAxis(deg, up) * velocity;
                Launch(arrowEntity, from + Vector3.Cross(up, velocity.normalized) * (deg * 0.006f), v, mult * 0.7f);
            }

            // Skyfall: a full-charge shot aimed well above the horizon
            float elevation = Mathf.Asin(Mathf.Clamp(velocity.normalized.y, -1f, 1f)) * Mathf.Rad2Deg;
            if (stage == 3 && elevation > 45f) volleys.Add(new Volley { Arrow = arrowEntity, Started = Time.realtimeSinceStartup, Stage = stage });
        }

        public static void ServerTick()
        {
            float now = Time.realtimeSinceStartup;
            for (int i = volleys.Count - 1; i >= 0; i--)
            {
                var v = volleys[i];
                bool gone = v.Arrow == null;
                Arrow a = gone ? null : v.Arrow.GetComponent<Arrow>();
                bool landed = gone || (a != null && !a.IsInFlight && now - v.Started > 0.4f);
                if (!landed && now - v.Started < 5f) continue;
                volleys.RemoveAt(i);
                if (gone) continue;
                Rain(v.Arrow, v.Arrow.transform.position);
            }
            for (int i = temps.Count - 1; i >= 0; i--)
            {
                if (now < temps[i].Until) continue;
                var e = temps[i].E; temps.RemoveAt(i);
                try
                {
                    if (e == null) continue;
                    var pk = e.CommonPickup;
                    if (pk != null && (pk.IsDocked || (pk.Interactors != null && pk.Interactors.Count > 0))) continue; // someone has it
                    e.Spawner.Destroy(e);
                }
                catch { }
            }
        }

        static void Rain(NetworkEntity template, Vector3 at)
        {
            for (int k = 0; k < 10; k++)
            {
                float ang = (float)(rng.NextDouble() * Math.PI * 2), r = (float)Math.Sqrt(rng.NextDouble()) * 3.2f;
                var target = at + new Vector3(Mathf.Cos(ang) * r, 0f, Mathf.Sin(ang) * r);
                var from = target + new Vector3(((float)rng.NextDouble() - 0.5f) * 2f, 16f + (float)rng.NextDouble() * 4f, ((float)rng.NextDouble() - 0.5f) * 2f);
                var vel = (target - from).normalized * 32f;
                Launch(template, from, vel, DamageAt[3] * 0.6f, 0.06f * k);
            }
        }

        static void Launch(NetworkEntity template, Vector3 at, Vector3 velocity, float mult, float delay = 0f)
        {
            Action go = () =>
            {
                try
                {
                    var prefab = template != null ? template.Prefab as NetworkPrefab : null;
                    if (prefab == null) return;
                    var e = ServerHalf.SpawnLoose(prefab, at, Quaternion.LookRotation(velocity));
                    if (e == null) return;
                    temps.Add(new Temp { E = e, Until = Time.realtimeSinceStartup + 8f });
                    ServerHalf.After(0.03f, () =>
                    {
                        if (e == null) return;
                        e.transform.position = at; e.transform.rotation = Quaternion.LookRotation(velocity);
                        var a = e.GetComponent<Arrow>();
                        if (a != null) { a.Shoot(velocity); if (a.ImpactTool != null) a.ImpactTool.OneOffMultiplier = mult; }
                        else { var rb = e.GetComponentInChildren<Rigidbody>(); if (rb != null) { rb.isKinematic = false; rb.velocity = velocity; } }
                    });
                }
                catch (Exception ex) { Main.Log.Warning("Bow skill arrow: " + ex.Message); }
            };
            if (delay <= 0f) go(); else ServerHalf.After(delay, go);
        }
    }
}
