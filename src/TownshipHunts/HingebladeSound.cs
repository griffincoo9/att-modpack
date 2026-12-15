// Sounds for the Hingeblade, all made here in code (no sound files): the mechanism working as it changes form,
// swings, hits, the vial filling with Heat, the burst charging, and Heat crackling when the vial is full.
using System;
using UnityEngine;

namespace TownshipHunts
{
    public static class HingeSynth
    {
        const int Rate = 22050;
        static readonly System.Random rnd = new System.Random(11);
        static float N() { return (float)rnd.NextDouble() * 2f - 1f; }
        static AudioClip Make(string name, float secs, Func<float, int, float> f, bool loop = false)
        {
            int n = (int)(Rate * secs); var d = new float[n];
            for (int i = 0; i < n; i++) d[i] = Mathf.Clamp(f((float)i / Rate, i), -1f, 1f);
            if (loop) for (int i = 0; i < 400 && i < n; i++) { float k = i / 400f; d[n - 1 - i] = d[n - 1 - i] * k + d[i] * (1 - k); } // smooth seam
            var c = AudioClip.Create("Hingeblade " + name, n, 1, Rate, false); c.SetData(d, 0); return c;
        }
        static float Sin(float t, float hz) { return Mathf.Sin(t * hz * 2f * Mathf.PI); }

        static AudioClip unlatch, tick, clunkBlade, clunkAxe, whoosh, axeHit, bladeHit, dullHit, fill, full, hum, crackle, emptyClink;
        public static AudioClip Unlatch => unlatch ?? (unlatch = Make("unlatch", 0.18f, (t, i) => Mathf.Exp(-t * 60f) * (0.6f * Sin(t, 1900f) + 0.5f * N()) + Mathf.Exp(-(t - 0.07f) * (t - 0.07f) * 9000f) * 0.5f * Sin(t, 2600f)));
        public static AudioClip Tick => tick ?? (tick = Make("tick", 0.05f, (t, i) => Mathf.Exp(-t * 150f) * (0.5f * Sin(t, 3200f) + 0.4f * N())));
        public static AudioClip ClunkBlade => clunkBlade ?? (clunkBlade = Make("lock blade", 0.5f, (t, i) => Mathf.Exp(-t * 14f) * 0.8f * Sin(t, 95f) + Mathf.Exp(-t * 9f) * (0.25f * Sin(t, 880f) + 0.15f * Sin(t, 1340f)) + Mathf.Exp(-t * 80f) * 0.6f * N()));
        public static AudioClip ClunkAxe => clunkAxe ?? (clunkAxe = Make("lock axe", 0.55f, (t, i) => Mathf.Exp(-t * 11f) * 0.9f * Sin(t, 70f) + Mathf.Exp(-t * 10f) * (0.2f * Sin(t, 620f) + 0.12f * Sin(t, 990f)) + Mathf.Exp(-t * 70f) * 0.7f * N()));
        public static AudioClip Whoosh
        {
            get
            {
                if (whoosh != null) return whoosh;
                float lp = 0f;
                return whoosh = Make("swing", 0.42f, (t, i) => { float env = Mathf.Sin(Mathf.Clamp01(t / 0.42f) * Mathf.PI); float a = 0.04f + 0.25f * env; lp += (N() - lp) * a; return lp * env * 1.6f; });
            }
        }
        public static AudioClip AxeHit => axeHit ?? (axeHit = Make("axe hit", 0.4f, (t, i) => Mathf.Exp(-t * 18f) * 0.9f * Sin(t, 65f + 40f * Mathf.Exp(-t * 30f)) + Mathf.Exp(-t * 35f) * 0.7f * N() + Mathf.Exp(-t * 20f) * 0.15f * Sin(t, 410f)));
        public static AudioClip BladeHit => bladeHit ?? (bladeHit = Make("blade hit", 0.7f, (t, i) => Mathf.Exp(-t * 60f) * 0.6f * N() + Mathf.Exp(-t * 6f) * (0.25f * Sin(t, 1810f) + 0.18f * Sin(t, 2730f) + 0.1f * Sin(t, 4120f)) + Mathf.Exp(-t * 25f) * 0.4f * Sin(t, 140f)));
        public static AudioClip DullHit => dullHit ?? (dullHit = Make("dull hit", 0.25f, (t, i) => Mathf.Exp(-t * 30f) * (0.6f * Sin(t, 180f) + 0.4f * N())));
        public static AudioClip Fill => fill ?? (fill = Make("heat in", 0.28f, (t, i) => { float f = 380f + 900f * (t / 0.28f); return Mathf.Exp(-t * 9f) * 0.35f * Sin(t, f) * (0.7f + 0.3f * Sin(t, 30f)) + Mathf.Exp(-t * 25f) * 0.15f * N(); }));
        public static AudioClip Full => full ?? (full = Make("heat full", 1.0f, (t, i) => Mathf.Exp(-t * 3.5f) * (0.3f * Sin(t, 1310f) + 0.2f * Sin(t, 1965f) + 0.1f * Sin(t, 2620f)) + Mathf.Exp(-t * 40f) * 0.2f * N()));
        public static AudioClip EmptyClink => emptyClink ?? (emptyClink = Make("empty", 0.2f, (t, i) => Mathf.Exp(-t * 30f) * (0.3f * Sin(t, 760f) + 0.2f * N())));
        public static AudioClip Hum => hum ?? (hum = Make("charge", 1.0f, (t, i) => 0.4f * Sin(t, 110f) + 0.25f * Sin(t, 220f) + 0.12f * Sin(t, 331f) + 0.06f * N(), true));
        public static AudioClip Crackle => crackle ?? (crackle = Make("crackle", 1.5f, (t, i) => (rnd.NextDouble() < 0.0025 ? 1f : 0f) * 0.9f + 0.03f * N(), true));
    }

    // Plays the Hingeblade's sounds. One-shots on one source, the charge hum and full-vial crackle on their own loops.
    public sealed class HingeVoice
    {
        readonly AudioSource shot, hum, crackle;
        float nextTick, nextWhoosh;

        public HingeVoice(GameObject on)
        {
            shot = Src(on, null, false);
            hum = Src(on, HingeSynth.Hum, true);
            crackle = Src(on, HingeSynth.Crackle, true);
        }

        static AudioSource Src(GameObject on, AudioClip clip, bool loop)
        {
            var a = on.AddComponent<AudioSource>();
            a.spatialBlend = 1f; a.rolloffMode = AudioRolloffMode.Linear; a.minDistance = 1f; a.maxDistance = 25f; a.playOnAwake = false;
            if (loop) { a.clip = clip; a.loop = true; a.volume = 0f; a.Play(); }
            return a;
        }

        public void Play(AudioClip c, float volume, float pitch)
        {
            if (c == null || shot == null) return;
            shot.pitch = pitch * (0.96f + UnityEngine.Random.value * 0.08f);
            shot.PlayOneShot(c, volume);
        }

        // called every frame while the form is changing: gears ticking faster as the parts move faster
        public void Mechanism(float partSpeed)
        {
            if (partSpeed < 0.05f || Time.time < nextTick) return;
            nextTick = Time.time + Mathf.Lerp(0.11f, 0.035f, Mathf.Clamp01(partSpeed / 1.5f));
            Play(HingeSynth.Tick, 0.35f, 0.9f + Mathf.Clamp01(partSpeed / 1.5f) * 0.3f);
        }

        public void Swing(float tipSpeed, bool blade)
        {
            if (tipSpeed < 6f || Time.time < nextWhoosh) return;
            nextWhoosh = Time.time + 0.45f;
            Play(HingeSynth.Whoosh, Mathf.Clamp01((tipSpeed - 6f) / 10f) * 0.8f + 0.2f, blade ? 1.25f : 0.8f);
        }

        public void Loops(float charge, float heatFrac)
        {
            if (hum != null) { hum.volume = Mathf.MoveTowards(hum.volume, charge > 0f ? 0.25f + 0.45f * charge : 0f, Time.deltaTime * 3f); hum.pitch = 0.8f + charge * 1.2f; }
            if (crackle != null) crackle.volume = Mathf.MoveTowards(crackle.volume, heatFrac >= 0.999f ? 0.35f : (heatFrac > 0.6f ? (heatFrac - 0.6f) * 0.4f : 0f), Time.deltaTime);
        }
    }
}
