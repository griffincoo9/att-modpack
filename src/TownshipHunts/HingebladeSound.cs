// Sounds for the Hingeblade, all made here in code (no sound files): the mechanism working as it changes form,
// swings, hits, the vial filling with Heat, the burst charging, and Heat crackling when the vial is full.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace TownshipHunts
{
    public static class HingeSynth
    {
        const int Rate = 22050;
        static readonly System.Random rnd = new System.Random(11);
        static float N() { return (float)rnd.NextDouble() * 2f - 1f; }
        public const int SampleRate = Rate;
        static Snd Make(string name, float secs, Func<float, int, float> f, bool loop = false)
        {
            int n = (int)(Rate * secs); var d = new float[n];
            for (int i = 0; i < n; i++) d[i] = Mathf.Clamp(f((float)i / Rate, i), -1f, 1f);
            if (loop) for (int i = 0; i < 400 && i < n; i++) { float k = i / 400f; d[n - 1 - i] = d[n - 1 - i] * k + d[i] * (1 - k); } // smooth seam
            return new Snd { Name = "Hingeblade " + name, Data = d };
        }
        static float Sin(float t, float hz) { return Mathf.Sin(t * hz * 2f * Mathf.PI); }

        static Snd boom, unlatch, tick, clunkBlade, clunkAxe, whoosh, axeHit, bladeHit, dullHit, fill, full, hum, crackle, emptyClink;
        public static Snd Boom => boom ?? (boom = Make("burst", 0.9f, (t, i) => Mathf.Exp(-t * 5f) * N() * (1f - t / 0.9f) * 0.8f + Mathf.Exp(-t * 8f) * Sin(t, 55f + 30f * Mathf.Exp(-t * 12f)) * 0.9f + Mathf.Exp(-t * 30f) * 0.5f * N()));
        public static Snd Unlatch => unlatch ?? (unlatch = Make("unlatch", 0.18f, (t, i) => Mathf.Exp(-t * 60f) * (0.6f * Sin(t, 1900f) + 0.5f * N()) + Mathf.Exp(-(t - 0.07f) * (t - 0.07f) * 9000f) * 0.5f * Sin(t, 2600f)));
        public static Snd Tick => tick ?? (tick = Make("tick", 0.05f, (t, i) => Mathf.Exp(-t * 150f) * (0.5f * Sin(t, 3200f) + 0.4f * N())));
        public static Snd ClunkBlade => clunkBlade ?? (clunkBlade = Make("lock blade", 0.5f, (t, i) => Mathf.Exp(-t * 14f) * 0.8f * Sin(t, 95f) + Mathf.Exp(-t * 9f) * (0.25f * Sin(t, 880f) + 0.15f * Sin(t, 1340f)) + Mathf.Exp(-t * 80f) * 0.6f * N()));
        public static Snd ClunkAxe => clunkAxe ?? (clunkAxe = Make("lock axe", 0.55f, (t, i) => Mathf.Exp(-t * 11f) * 0.9f * Sin(t, 70f) + Mathf.Exp(-t * 10f) * (0.2f * Sin(t, 620f) + 0.12f * Sin(t, 990f)) + Mathf.Exp(-t * 70f) * 0.7f * N()));
        public static Snd Whoosh
        {
            get
            {
                if (whoosh != null) return whoosh;
                float lp = 0f;
                return whoosh = Make("swing", 0.42f, (t, i) => { float env = Mathf.Sin(Mathf.Clamp01(t / 0.42f) * Mathf.PI); float a = 0.04f + 0.25f * env; lp += (N() - lp) * a; return lp * env * 1.6f; });
            }
        }
        public static Snd AxeHit => axeHit ?? (axeHit = Make("axe hit", 0.4f, (t, i) => Mathf.Exp(-t * 18f) * 0.9f * Sin(t, 65f + 40f * Mathf.Exp(-t * 30f)) + Mathf.Exp(-t * 35f) * 0.7f * N() + Mathf.Exp(-t * 20f) * 0.15f * Sin(t, 410f)));
        public static Snd BladeHit => bladeHit ?? (bladeHit = Make("blade hit", 0.7f, (t, i) => Mathf.Exp(-t * 60f) * 0.6f * N() + Mathf.Exp(-t * 6f) * (0.25f * Sin(t, 1810f) + 0.18f * Sin(t, 2730f) + 0.1f * Sin(t, 4120f)) + Mathf.Exp(-t * 25f) * 0.4f * Sin(t, 140f)));
        public static Snd DullHit => dullHit ?? (dullHit = Make("dull hit", 0.25f, (t, i) => Mathf.Exp(-t * 30f) * (0.6f * Sin(t, 180f) + 0.4f * N())));
        public static Snd Fill => fill ?? (fill = Make("heat in", 0.28f, (t, i) => { float f = 380f + 900f * (t / 0.28f); return Mathf.Exp(-t * 9f) * 0.35f * Sin(t, f) * (0.7f + 0.3f * Sin(t, 30f)) + Mathf.Exp(-t * 25f) * 0.15f * N(); }));
        public static Snd Full => full ?? (full = Make("heat full", 1.0f, (t, i) => Mathf.Exp(-t * 3.5f) * (0.3f * Sin(t, 1310f) + 0.2f * Sin(t, 1965f) + 0.1f * Sin(t, 2620f)) + Mathf.Exp(-t * 40f) * 0.2f * N()));
        public static Snd EmptyClink => emptyClink ?? (emptyClink = Make("empty", 0.2f, (t, i) => Mathf.Exp(-t * 30f) * (0.3f * Sin(t, 760f) + 0.2f * N())));
        public static Snd Hum => hum ?? (hum = Make("charge", 1.0f, (t, i) => 0.4f * Sin(t, 110f) + 0.25f * Sin(t, 220f) + 0.12f * Sin(t, 331f) + 0.06f * N(), true));
        public static Snd Crackle => crackle ?? (crackle = Make("crackle", 1.5f, (t, i) => (rnd.NextDouble() < 0.0025 ? 1f : 0f) * 0.9f + 0.03f * N(), true));
    }

    public sealed class Snd
    {
        public string Name; public float[] Data; AudioClip clip;
        public AudioClip Clip { get { if (clip == null) { clip = AudioClip.Create(Name, Data.Length, 1, HingeSynth.SampleRate, false); clip.SetData(Data, 0); } return clip; } }
    }

    // Plays the Hingeblade's sounds. ATT's audio runs through Wwise, so the sounds are mixed here and streamed
    // into Wwise through the 3D sound event TavernVoice loads (the same one players' voices use), from a point
    // on the weapon. If that isn't available it falls back to Unity's own audio.
    public sealed class HingeVoice
    {
        sealed class Playing { public float[] Data; public double Pos, Step; public float Vol; }
        readonly List<Playing> playing = new List<Playing>();
        readonly object sync = new object();
        double humPos, cracklePos; volatile float humVol, humPitch = 1f, crackleVol;
        float humVolNow, crackleVolNow;
        float nextTick, nextWhoosh;

        readonly GameObject emitter;
        uint playingId; float nextPost;
        bool wwiseTried, useUnity;
        AudioSource shot, hum, crackle;
        const int OutRate = 48000;

        public HingeVoice(GameObject on)
        {
            emitter = new GameObject("Hingeblade sound");
            emitter.transform.SetParent(on.transform, false);
            emitter.transform.localPosition = new Vector3(0f, 0f, 0.7f);
        }

        // keep the Wwise stream running (called every frame)
        public void Keep()
        {
            if (useUnity || emitter == null) return;
            if (playingId != 0 || Time.realtimeSinceStartup < nextPost) return;
            nextPost = Time.realtimeSinceStartup + 5f;
            try
            {
                if (!AkSoundEngine.IsInitialized()) return;
                if (emitter.GetComponent<AkGameObj>() == null) { var ak = emitter.AddComponent<AkGameObj>(); ak.Register(); ak.AttachToTransform(emitter.transform); }
                playingId = AkAudioInputManager.PostAudioInputEvent("Play_ModVoice", emitter, Samples, Format);
                if (playingId == 0 && wwiseTried) { FallBack("the Play_ModVoice sound event isn't loaded (TavernVoice)"); }
                wwiseTried = true;
            }
            catch (Exception ex) { FallBack(ex.Message); }
        }

        void FallBack(string why)
        {
            useUnity = true;
            Main.Log.Warning("Hingeblade sounds: Wwise stream unavailable (" + why + "); using Unity audio.");
            var on = emitter.transform.parent.gameObject;
            shot = Src(on, null, false); hum = Src(on, HingeSynth.Hum.Clip, true); crackle = Src(on, HingeSynth.Crackle.Clip, true);
        }

        static AudioSource Src(GameObject on, AudioClip clip, bool loop)
        {
            var a = on.AddComponent<AudioSource>();
            a.spatialBlend = 1f; a.rolloffMode = AudioRolloffMode.Linear; a.minDistance = 1f; a.maxDistance = 25f; a.playOnAwake = false;
            if (loop) { a.clip = clip; a.loop = true; a.volume = 0f; a.Play(); }
            return a;
        }

        public void Stop()
        {
            try { if (playingId != 0) AkSoundEngine.StopPlayingID(playingId); } catch { }
            playingId = 0;
        }

        void Format(uint id, AkAudioFormat format)
        {
            format.channelConfig.SetStandard(4u); // mono
            format.uSampleRate = OutRate;
        }

        // Wwise's audio thread asks for the next block of sound
        bool Samples(uint id, uint channel, float[] buf)
        {
            Array.Clear(buf, 0, buf.Length);
            double baseStep = (double)HingeSynth.SampleRate / OutRate;
            lock (sync)
            {
                for (int v = playing.Count - 1; v >= 0; v--)
                {
                    var p = playing[v];
                    for (int i = 0; i < buf.Length; i++)
                    {
                        int k = (int)p.Pos; if (k + 1 >= p.Data.Length) { playing.RemoveAt(v); break; }
                        float f = (float)(p.Pos - k);
                        buf[i] += (p.Data[k] * (1f - f) + p.Data[k + 1] * f) * p.Vol;
                        p.Pos += p.Step;
                    }
                }
            }
            Loop(buf, HingeSynth.Hum.Data, ref humPos, baseStep * humPitch, humVol);
            Loop(buf, HingeSynth.Crackle.Data, ref cracklePos, baseStep, crackleVol);
            for (int i = 0; i < buf.Length; i++) { float x = buf[i]; buf[i] = x / (1f + Mathf.Abs(x) * 0.6f); } // soft limit
            return true;
        }

        static void Loop(float[] buf, float[] d, ref double pos, double step, float vol)
        {
            if (vol <= 0.001f) return;
            for (int i = 0; i < buf.Length; i++)
            {
                int k = (int)pos; float f = (float)(pos - k);
                buf[i] += (d[k % d.Length] * (1f - f) + d[(k + 1) % d.Length] * f) * vol;
                pos += step; if (pos >= d.Length) pos -= d.Length;
            }
        }

        public void Play(Snd c, float volume, float pitch)
        {
            if (c == null) return;
            pitch *= 0.96f + UnityEngine.Random.value * 0.08f;
            if (useUnity) { if (shot != null) { shot.pitch = pitch; shot.PlayOneShot(c.Clip, volume); } return; }
            lock (sync)
            {
                if (playing.Count > 12) playing.RemoveAt(0);
                playing.Add(new Playing { Data = c.Data, Pos = 0, Step = pitch * (double)HingeSynth.SampleRate / OutRate, Vol = volume * 1.4f });
            }
        }

        // called every frame while the form is changing: gears ticking faster as the parts move faster
        public void Mechanism(float partSpeed)
        {
            if (partSpeed < 0.05f || Time.time < nextTick) return;
            nextTick = Time.time + Mathf.Lerp(0.11f, 0.035f, Mathf.Clamp01(partSpeed / 1.5f));
            Play(HingeSynth.Tick, 0.4f, 0.9f + Mathf.Clamp01(partSpeed / 1.5f) * 0.3f);
        }

        public void Swing(float tipSpeed, bool blade)
        {
            if (tipSpeed < 6f || Time.time < nextWhoosh) return;
            nextWhoosh = Time.time + 0.45f;
            Play(HingeSynth.Whoosh, Mathf.Clamp01((tipSpeed - 6f) / 10f) * 0.8f + 0.2f, blade ? 1.25f : 0.8f);
        }

        public void Loops(float charge, float heatFrac)
        {
            Keep();
            humVolNow = Mathf.MoveTowards(humVolNow, charge > 0f ? 0.25f + 0.45f * charge : 0f, Time.deltaTime * 3f);
            crackleVolNow = Mathf.MoveTowards(crackleVolNow, heatFrac >= 0.999f ? 0.35f : (heatFrac > 0.6f ? (heatFrac - 0.6f) * 0.4f : 0f), Time.deltaTime);
            humVol = humVolNow; humPitch = 0.8f + charge * 1.2f; crackleVol = crackleVolNow;
            if (useUnity)
            {
                if (hum != null) { hum.volume = humVolNow; hum.pitch = humPitch; }
                if (crackle != null) crackle.volume = crackleVolNow;
            }
        }
    }
}
