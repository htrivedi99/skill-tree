using System.Collections.Generic;
using UnityEngine;

namespace StylizedFireKit
{
    /// <summary>
    /// Pooled stylized fires for systems that drive many at once (spreading fire fronts, burning oil pools):
    /// <code>
    /// var f = StylizedFirePool.Spawn(pos, 2f);                                     // 2 m fire, grows in over 0.5 s
    /// var pool = StylizedFirePool.Spawn(pos, 3f, 0.4f, StylizedFire.Footprint.Box, 0.5f, yawDeg);   // oil pool / trench
    /// f.FadeTo(0.4f, 1f);                                                          // burn down (strength 0..1)
    /// StylizedFirePool.Release(f, 0.8f);                                           // die out, then back to the pool
    /// </code>
    /// A released fire stops emitting, lets its last particles finish, then is deactivated and reused (no Instantiate
    /// or Destroy once the pool is warm: <see cref="Prewarm"/>). Only the <see cref="MaxLights"/> biggest live fires keep
    /// their flicker light (each costs a realtime point light); the rest still have their glow and ground glow.
    /// Never Destroy a pooled fire yourself; Release it.
    /// </summary>
    public static class StylizedFirePool
    {
        /// Live fires that keep a flicker light (the biggest by size x strength target).
        public static int MaxLights = 8;

        static GameObject prefab;
        static Transform root;
        static readonly Stack<StylizedFire> free = new();
        static readonly List<StylizedFire> live = new();
        static readonly List<StylizedFire> dying = new();
        static readonly Dictionary<StylizedFire, float> targets = new();
        static PoolHost host;

        public static int LiveCount => live.Count;
        public static int DyingCount => dying.Count;
        public static int FreeCount => free.Count;
        public static IReadOnlyList<StylizedFire> Live => live;

        static bool Ready()
        {
            if (prefab && root) return true;
            prefab = Resources.Load<GameObject>("StylizedFire");
            if (!prefab) { Debug.LogError("[StylizedFire] stylized fire pool: Resources/StylizedFire missing"); return false; }
            var go = new GameObject("StylizedFirePool");
            Object.DontDestroyOnLoad(go);
            root = go.transform;
            host = go.AddComponent<PoolHost>();
            free.Clear(); live.Clear(); dying.Clear(); targets.Clear();
            return true;
        }

        /// <summary>Make <paramref name="count"/> idle fires up front so later spawns never instantiate.</summary>
        public static void Prewarm(int count)
        {
            if (!Ready()) return;
            for (int i = free.Count; i < count; i++) free.Push(Make());
        }

        static StylizedFire Make()
        {
            var go = Object.Instantiate(prefab, root);
            go.name = "StylizedFire (pooled)";
            go.SetActive(false);
            return go.GetComponent<StylizedFire>();
        }

        /// <summary>
        /// Start a fire of <paramref name="size"/> metres at <paramref name="position"/> (ground level). It grows in over
        /// <paramref name="growIn"/> seconds (0 = full at once, prewarmed). <paramref name="footprint"/> null = automatic
        /// (point below 1.5 m, circle above); Box takes <paramref name="boxDepth"/> (fraction of the width) and turns by
        /// <paramref name="yawDegrees"/>.
        /// </summary>
        public static StylizedFire Spawn(Vector3 position, float size, float growIn = 0.5f, StylizedFire.Footprint? footprint = null,
                                         float boxDepth = 1f, float yawDegrees = 0f, float intensity = 1f, float smoke = 1f)
        {
            if (!Ready()) return null;
            var f = free.Count > 0 ? free.Pop() : Make();
            f.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yawDegrees, 0f));
            f.size = Mathf.Max(0.1f, size);
            f.autoFootprint = footprint == null;
            if (footprint != null) f.footprint = footprint.Value;
            f.boxDepth = boxDepth;
            f.intensity = intensity;
            f.smoke = smoke;
            f.onFaded = null;
            f.strength = growIn > 0f ? 0f : 1f;
            f.gameObject.SetActive(true);         // Awake/OnEnable: Apply, then the systems prewarm at this strength
            f.Apply();
            foreach (var ps in f.Systems)
            {
                var m = ps.main;
                m.prewarm = growIn <= 0f;          // a fire that grows in starts empty: no prewarm simulation on spawn
                ps.Clear();
                ps.Play();
            }
            if (growIn > 0f) f.FadeTo(1f, growIn);
            live.Add(f);
            targets[f] = 1f;
            Budget();
            return f;
        }

        /// <summary>Change a live fire's size (metres) without restarting it.</summary>
        public static void Resize(StylizedFire f, float size) { if (f) { f.SetSize(size); Budget(); } }

        /// <summary>Burn a live fire up or down (strength 0..1 over seconds) without releasing it.</summary>
        public static void SetStrength(StylizedFire f, float strength, float seconds = 0.4f)
        {
            if (!f) return;
            targets[f] = Mathf.Clamp01(strength);
            f.FadeTo(strength, seconds);
            Budget();
        }

        /// <summary>Let a fire die out over <paramref name="dieOut"/> seconds, then return it to the pool.</summary>
        public static void Release(StylizedFire f, float dieOut = 0.8f)
        {
            if (!f || !live.Remove(f)) return;
            targets.Remove(f);
            dying.Add(f);
            f.onFaded = Faded;
            f.FadeTo(0f, dieOut);
            Budget();
        }

        /// <summary>Release every live fire (level end).</summary>
        public static void ReleaseAll(float dieOut = 0.5f)
        {
            for (int i = live.Count - 1; i >= 0; i--) Release(live[i], dieOut);
        }

        static void Faded(StylizedFire f)
        {
            // emitting nothing now: stop, and the host recycles it once its last particles are gone
            f.onFaded = null;
            foreach (var ps in f.Systems) ps.Stop(false, ParticleSystemStopBehavior.StopEmitting);
        }

        /// Keep the flicker light on the MaxLights biggest live fires only.
        static void Budget()
        {
            live.Sort((a, b) => (b.size * targets.GetValueOrDefault(b, 1f)).CompareTo(a.size * targets.GetValueOrDefault(a, 1f)));
            for (int i = 0; i < live.Count; i++)
            {
                bool on = i < MaxLights;
                if (live[i].lightOn != on) { live[i].lightOn = on; if (live[i].flicker) live[i].flicker.gameObject.SetActive(on); }
            }
            foreach (var d in dying) if (d.flicker && d.flicker.gameObject.activeSelf && d.strength <= 0.01f) d.flicker.gameObject.SetActive(false);
        }

        static void Tick()
        {
            for (int i = dying.Count - 1; i >= 0; i--)
            {
                var f = dying[i];
                if (!f) { dying.RemoveAt(i); continue; }
                if (f.Fading) continue;
                bool alive = false;
                foreach (var ps in f.Systems) if (ps.IsAlive(false)) { alive = true; break; }
                if (alive) continue;
                dying.RemoveAt(i);
                f.gameObject.SetActive(false);
                f.strength = 1f;
                f.lightOn = true;
                free.Push(f);
            }
        }

        class PoolHost : MonoBehaviour
        {
            int frame;
            void Update()
            {
                if (dying.Count == 0 || (++frame & 3) != 0) return;   // check the dying fires every 4th frame
                Tick();
            }
        }
    }
}
