using UnityEngine;

namespace StylizedFireKit
{
    /// <summary>
    /// The stylized fire prefab's one control: scales the whole effect (every layer's size, speed, life, rate, emitter
    /// shape and the flicker light) from a fire width in metres, from a 1 m campfire to a 4 m inferno or oil pool.
    /// Layers: red (alpha, order 0), orange (alpha, 1), yellow (additive HDR, 2) flame
    /// tongues made of many small noise-dissolved particles, a hot additive core at the base, soft smoke behind, additive
    /// embers, a soft additive glow plus a ground glow, and a Lights-module point light that flickers.
    /// Change the fields and call <see cref="Apply"/> (done for you in Awake and in the inspector). For many fires at
    /// once (spawn, grow in, die out, pooled) use <see cref="StylizedFirePool"/>.
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class StylizedFire : MonoBehaviour
    {
        public enum Footprint { Point, Circle, Box }

        [Tooltip("Width of the fire at its base, metres (1 = campfire, 4 = inferno / oil pool).")]
        [Min(0.1f)] public float size = 1f;
        [Tooltip("Flame rise as a multiple of the width at 1 m (1.15 reads as a ~1.4x tall campfire once the tongues' own height is added); big fires flatten towards 0.8x of it.")]
        [Range(0.6f, 3f)] public float heightRatio = 1.15f;
        [Tooltip("Particle rate multiplier on top of the size-based rate.")]
        [Range(0.1f, 3f)] public float rate = 1f;
        [Tooltip("Brightness of the additive core, glow and light.")]
        [Range(0f, 3f)] public float intensity = 1f;
        [Tooltip("Smoke amount multiplier (0 = none).")]
        [Range(0f, 3f)] public float smoke = 1f;
        [Tooltip("How much fire there is right now, 0..1 (grow in / die out): scales rates, tongue size and rise, glow and light. 0 emits nothing.")]
        [Range(0f, 1f)] public float strength = 1f;
        [Tooltip("Emitter footprint. Auto picks Point below 1.5 m and Circle above (a circle emits densest at its centre).")]
        public bool autoFootprint = true;
        public Footprint footprint = Footprint.Point;
        [Tooltip("Box footprint depth as a fraction of the width (oil pools, trenches). The box turns with the transform.")]
        [Range(0.2f, 1f)] public float boxDepth = 1f;
        [Tooltip("The flicker light (Lights module). The pool turns it off on all but its brightest fires.")]
        public bool lightOn = true;

        [Header("Layers (set by the builder)")]
        public ParticleSystem red, orange, yellow, core, smokeLayer, embers, glow, groundGlow, flicker;

        /// Height / width actually used: heightRatio at 1 m, easing to 0.8x of it at 4 m and above.
        public float EffectiveRatio => heightRatio * Mathf.Lerp(1f, 0.8f, Mathf.Clamp01((size - 1f) / 3f));
        public float Height => size * EffectiveRatio;

        // fade state (FadeTo); the pool hooks onFaded to recycle a fire once it has died out
        float fadeFrom, fadeTo, fadeTime, fadeLength, lastApply;
        bool fading;
        internal System.Action<StylizedFire> onFaded;
        public bool Fading => fading;

        ParticleSystem[] systems;
        /// Every layer's system (cached; includes the inactive ones).
        public ParticleSystem[] Systems => systems ??= GetComponentsInChildren<ParticleSystem>(true);

        void Awake() => Apply();
        void OnValidate() { if (isActiveAndEnabled) Apply(); }

        /// <summary>Set the width in metres and re-apply (keeps the other settings).</summary>
        public void SetSize(float metres) { size = Mathf.Max(0.1f, metres); Apply(); }

        /// <summary>Set the strength (0..1) at once and re-apply.</summary>
        public void SetStrength(float k) { fading = false; strength = Mathf.Clamp01(k); Apply(); }

        /// <summary>Ease the strength to <paramref name="target"/> over <paramref name="seconds"/> (re-applies at most 20 times a second).</summary>
        public void FadeTo(float target, float seconds)
        {
            target = Mathf.Clamp01(target);
            if (seconds <= 0f) { SetStrength(target); onFaded?.Invoke(this); return; }
            fadeFrom = strength; fadeTo = target; fadeTime = 0f; fadeLength = seconds; fading = true;
        }

        void Update()
        {
            if (!fading) return;
            fadeTime += Time.deltaTime;
            float u = Mathf.Clamp01(fadeTime / fadeLength);
            strength = Mathf.Lerp(fadeFrom, fadeTo, u * u * (3f - 2f * u));
            if (u >= 1f || Time.time - lastApply >= 0.05f) Apply();
            if (u >= 1f) { fading = false; onFaded?.Invoke(this); }
        }

        public void Apply()
        {
            lastApply = Time.time;
            float s = Mathf.Max(0.1f, size);
            float k = Mathf.Clamp01(strength);
            float grow = Mathf.Lerp(0.45f, 1f, k);      // tongue size and rise while growing in / dying out
            float H = Height * Mathf.Lerp(0.55f, 1f, k);
            float ls = Mathf.Pow(s, 0.35f);             // bigger fires live longer and look slower
            float sz = Mathf.Pow(s, 0.75f) * grow;      // tongues grow slower than the fire: a big fire is more, smaller tongues
            float rt = Mathf.Pow(s, 1.1f) * rate * k;   // ... so its rate grows faster than the width
            var fp = autoFootprint ? (s < 1.5f ? Footprint.Point : Footprint.Circle) : footprint;

            // flame tongues (3D start size, ~1.7x taller than wide, tips up): rise to about H over their mean life, widest
            // near 30% height (big at birth, shrinking), pulled towards a point above the fire so the top tapers into tips.
            // Red is the outer silhouette (widest emitter, biggest tongues, drawn behind orange); yellow stays low, small
            // and central, over the additive core that makes the base the hottest part.
            float flameLife = 1.1f * ls;
            float vy = H * 1.0f / flameLife;
            Flame(red, fp, s, H, 0.85f * ls, 1.4f * ls, vy * 0.95f, new Vector2(0.42f, 0.7f) * sz, new Vector2(0.72f, 1.2f) * sz, 22f * rt, 0.18f, 1.15f);
            Flame(orange, fp, s, H, 0.7f * ls, 1.2f * ls, vy, new Vector2(0.34f, 0.56f) * sz, new Vector2(0.58f, 0.96f) * sz, 26f * rt, 0.13f, 0.95f);
            Flame(yellow, fp, s, H, 0.3f * ls, 0.5f * ls, vy * 0.32f, new Vector2(0.26f, 0.4f) * sz, new Vector2(0.42f, 0.66f) * sz, 12f * rt, 0.04f, 0.4f);

            if (core)
            {
                // the hot base: soft white-yellow additive glows sitting low and centred, rising a little into the yellow
                var m = core.main;
                m.startLifetime = new ParticleSystem.MinMaxCurve(0.4f * ls, 0.7f * ls);
                m.startSize3D = true;
                m.startSizeX = new ParticleSystem.MinMaxCurve(0.5f * sz, 0.65f * sz);
                m.startSizeY = new ParticleSystem.MinMaxCurve(0.75f * sz, 1.0f * sz);
                m.startSizeZ = new ParticleSystem.MinMaxCurve(0.5f * sz, 0.65f * sz);
                m.startColor = new Color(1f, 0.93f, 0.72f, 0.4f * intensity / Mathf.Pow(Mathf.Max(1f, s), 0.8f));   // big fires stack more of it: keep the base hot, not a flat white blob
                var v = core.velocityOverLifetime;
                v.y = new ParticleSystem.MinMaxCurve(0.15f * vy, 0.3f * vy);
                v.x = new ParticleSystem.MinMaxCurve(-0.02f * s, 0.02f * s);
                v.z = new ParticleSystem.MinMaxCurve(-0.02f * s, 0.02f * s);
                var e = core.emission;
                e.rateOverTime = 9f * Mathf.Pow(s, 0.9f) * rate * k;
                Shape(core, fp, s * 0.3f, 0.38f * sz);
            }

            if (smokeLayer)
            {
                // light grey-violet, continuous: many big soft puffs born near the tips, drifting up and off downwind
                var m = smokeLayer.main;
                m.startLifetime = new ParticleSystem.MinMaxCurve(2.0f * ls, 3.4f * ls);
                m.startSize = new ParticleSystem.MinMaxCurve(1.1f * sz, 2.1f * sz);
                var v = smokeLayer.velocityOverLifetime;
                v.y = new ParticleSystem.MinMaxCurve(0.4f * vy, 0.6f * vy);
                v.x = new ParticleSystem.MinMaxCurve(0.15f * s, 0.4f * s);
                v.z = new ParticleSystem.MinMaxCurve(0.0f * s, 0.25f * s);
                var e = smokeLayer.emission;
                e.rateOverTime = 9f * Mathf.Pow(s, 0.9f) * rate * smoke * Mathf.Sqrt(k);
                Shape(smokeLayer, fp, s * 0.5f, H * 0.78f);
                var n = smokeLayer.noise;
                n.strength = 0.3f * s;
                smokeLayer.gameObject.SetActive(smoke > 0.01f);
            }

            if (embers)
            {
                // born near the tips (not through the body, where they read as white flecks)
                var m = embers.main;
                m.startLifetime = new ParticleSystem.MinMaxCurve(1.6f * ls, 3.2f * ls);
                m.startSize = new ParticleSystem.MinMaxCurve(0.035f * Mathf.Sqrt(s), 0.08f * Mathf.Sqrt(s));
                var v = embers.velocityOverLifetime;
                v.y = new ParticleSystem.MinMaxCurve(0.4f * Mathf.Sqrt(s) * 1.4f, 1.6f * Mathf.Sqrt(s) * 1.4f);
                var e = embers.emission;
                e.rateOverTime = 30f * Mathf.Pow(s, 0.8f) * rate * k;
                Shape(embers, fp, s * 0.6f, H * 0.7f);
                var n = embers.noise;
                n.strength = 0.7f * Mathf.Sqrt(s);
            }

            if (glow)
            {
                var m = glow.main;
                m.startSize = new ParticleSystem.MinMaxCurve(1.5f * s * grow, 1.9f * s * grow);
                m.startColor = new Color(1f, 0.42f, 0.12f, 0.24f * intensity * k);
                glow.transform.localPosition = new Vector3(0f, H * 0.32f, 0f);
            }
            if (groundGlow)
            {
                var m = groundGlow.main;
                m.startSize = new ParticleSystem.MinMaxCurve(3.0f * s * grow, 3.6f * s * grow);
                m.startColor = new Color(1f, 0.38f, 0.1f, 0.55f * intensity * k);
                groundGlow.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            }
            if (flicker)
            {
                var l = flicker.lights;
                l.intensityMultiplier = 6f * intensity * Mathf.Sqrt(s) * k;
                l.rangeMultiplier = 6f * Mathf.Sqrt(s) * grow;
                flicker.transform.localPosition = new Vector3(0f, H * 0.32f, 0f);
                Shape(flicker, Footprint.Point, s * 0.3f, 0f);
                if (flicker.gameObject.activeSelf != lightOn) flicker.gameObject.SetActive(lightOn);
            }
        }

        void Flame(ParticleSystem ps, Footprint fp, float s, float H, float life0, float life1, float vy, Vector2 width, Vector2 height, float rateOverTime, float spread, float footprintScale)
        {
            if (!ps) return;
            var m = ps.main;
            m.startLifetime = new ParticleSystem.MinMaxCurve(life0, life1);
            m.startSize3D = true;
            m.startSizeX = new ParticleSystem.MinMaxCurve(width.x, width.y);
            m.startSizeY = new ParticleSystem.MinMaxCurve(height.x, height.y);
            m.startSizeZ = new ParticleSystem.MinMaxCurve(width.x, width.y);
            var v = ps.velocityOverLifetime;
            v.y = new ParticleSystem.MinMaxCurve(vy * 0.8f, vy * 1.2f);
            v.x = new ParticleSystem.MinMaxCurve(-spread * s, spread * s);
            v.z = new ParticleSystem.MinMaxCurve(-spread * s, spread * s);
            v.radial = new ParticleSystem.MinMaxCurve(-0.7f * s);
            v.orbitalOffsetY = H * 1.1f;
            var e = ps.emission;
            e.rateOverTime = rateOverTime;
            Shape(ps, fp, s * footprintScale, 0.3f * height.x);   // tongue bases sit on the ground, not cut by it
            var n = ps.noise;
            n.strength = 0.3f * s;
        }

        void Shape(ParticleSystem ps, Footprint fp, float width, float y)
        {
            var sh = ps.shape;
            sh.enabled = true;
            sh.position = new Vector3(0f, y, 0f);
            sh.rotation = new Vector3(-90f, 0f, 0f);    // circle / box faces up
            sh.radiusThickness = 1f;
            switch (fp)
            {
                case Footprint.Point:
                    sh.shapeType = ParticleSystemShapeType.Circle;
                    sh.radius = Mathf.Max(0.02f, width * 0.32f);   // ~0.65x the width across
                    break;
                case Footprint.Circle:
                    // emitting over the whole disc with a uniform radius pick puts most particles near the centre
                    sh.shapeType = ParticleSystemShapeType.Circle;
                    sh.radius = width * 0.45f;
                    break;
                case Footprint.Box:
                    sh.shapeType = ParticleSystemShapeType.Box;
                    sh.scale = new Vector3(width * 0.85f, width * 0.85f * boxDepth, 0.05f);
                    break;
            }
        }
    }
}
