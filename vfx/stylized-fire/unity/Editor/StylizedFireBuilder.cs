using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace StylizedFireKit.EditorTools
{
    /// <summary>
    /// Writes the stylized fire prefab and its materials from code (so it can be rebuilt headless):
    /// <c>Unity -batchmode -quit -executeMethod StylizedFireKit.EditorTools.StylizedFireBuilder.Build</c>, or
    /// the menu Tools/Stylized Fire/Rebuild Prefab.
    ///
    /// Output: Assets/StylizedFire/Resources/StylizedFire.prefab, Materials/SF_*.mat, Prefabs/SF_FireLight.prefab.
    /// </summary>
    public static class StylizedFireBuilder
    {
        const string Root = "Assets/StylizedFire";
        const string ShaderPath = Root + "/Shaders/StylizedFire.shader";
        public const string PrefabPath = Root + "/Resources/StylizedFire.prefab";
        const string LightPath = Root + "/Prefabs/SF_FireLight.prefab";

        [MenuItem("Tools/Stylized Fire/Rebuild Prefab")]
        public static void Build()
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
            if (!shader) { Debug.LogError("[StylizedFire] shader missing at " + ShaderPath); return; }

            // ---- materials ------------------------------------------------------------------------------------------
            // flame tongues: pointed tops, outlines warped into licks (+ the noise dissolve eroding them)
            System.Action<Material> tongue = m =>
            {
                m.SetFloat("_MaskShape", 1f);
                m.SetFloat("_MaskDistort", 0.3f);
                m.SetFloat("_MaskPower", 0.8f);
            };
            var flameAlpha = Mat(shader, "SF_FlameAlpha", additive: false, m =>
            {
                tongue(m);
                m.SetFloat("_Intensity", 2f);
            });
            var flameAdd = Mat(shader, "SF_FlameAdditive", additive: true, m =>
            {
                tongue(m);
                m.SetFloat("_Intensity", 1.6f);
                m.SetFloat("_NoiseScale", 6f);
                m.SetFloat("_VoronoiMix", 0.35f);
            });
            var smoke = Mat(shader, "SF_Smoke", additive: false, m =>
            {
                m.SetFloat("_Intensity", 1f);
                m.SetFloat("_NoiseScale", 5f);
                m.SetFloat("_VoronoiDensity", 3f);
                m.SetFloat("_VoronoiMix", 0.55f);
                m.SetFloat("_TwirlStrength", 3f);
                m.SetVector("_NoiseScroll", new Vector4(0f, -0.3f, 0f, 0f));
                m.SetVector("_TwirlSpeed", new Vector4(0.03f, -0.18f, 0f, 0f));
                m.SetFloat("_SoftDistance", 0.4f);
                m.SetFloat("_EdgeSoft", 0.35f);        // soft-edged wisps, not cut-out chunks
                m.SetFloat("_NoiseAmount", 0.6f);
                m.SetFloat("_MaskPower", 1.3f);
            });
            var ember = Mat(shader, "SF_Ember", additive: true, m =>
            {
                m.SetFloat("_NoiseAmount", 0f);
                m.SetFloat("_MaskPower", 2.5f);
                m.SetFloat("_EdgeSoft", 0.5f);
                m.SetFloat("_DissolveBias", -0.5f);
                m.SetFloat("_Intensity", 3.5f);
                m.SetFloat("_SoftDistance", 0f);
            });
            var glow = Mat(shader, "SF_Glow", additive: true, m =>
            {
                m.SetFloat("_NoiseAmount", 0f);
                m.SetFloat("_MaskPower", 1.4f);
                m.SetFloat("_EdgeSoft", 0.5f);
                m.SetFloat("_DissolveBias", -0.5f);
                m.SetFloat("_Intensity", 2f);
                m.SetFloat("_SoftDistance", 0.5f);
            });
            var coreMat = Mat(shader, "SF_Core", additive: true, m =>
            {
                m.SetFloat("_NoiseAmount", 0f);
                m.SetFloat("_MaskShape", 1f);           // a soft tongue, so the hot base blends up into the yellow
                m.SetFloat("_MaskPower", 1.3f);
                m.SetFloat("_EdgeSoft", 0.5f);
                m.SetFloat("_DissolveBias", -0.5f);
                m.SetFloat("_Intensity", 1.35f);
                m.SetFloat("_SoftDistance", 0.2f);
            });
            var groundGlow = Mat(shader, "SF_GroundGlow", additive: true, m =>
            {
                m.SetFloat("_NoiseAmount", 0f);
                m.SetFloat("_MaskPower", 1.8f);
                m.SetFloat("_EdgeSoft", 0.5f);
                m.SetFloat("_DissolveBias", -0.5f);
                m.SetFloat("_Intensity", 1f);
                m.SetFloat("_SoftDistance", 0f);
            });

            // ---- flicker light prefab -------------------------------------------------------------------------------
            var lgo = new GameObject("SF_FireLight");
            var light = lgo.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.55f, 0.22f);
            light.intensity = 1f;
            light.range = 1f;
            light.shadows = LightShadows.None;
            Directory.CreateDirectory(Path.GetDirectoryName(LightPath));
            var lightPrefab = PrefabUtility.SaveAsPrefabAsset(lgo, LightPath).GetComponent<Light>();
            Object.DestroyImmediate(lgo);

            // ---- the fire -------------------------------------------------------------------------------------------
            var root = new GameObject("StylizedFire");
            var fire = root.AddComponent<StylizedFire>();

            var dissolveFlame = new AnimationCurve(new Keyframe(0f, 0.2f), new Keyframe(0.6f, 0.32f), new Keyframe(1f, 1f));
            var dissolveSmoke = new AnimationCurve(new Keyframe(0f, 0.3f), new Keyframe(0.35f, 0.25f), new Keyframe(1f, 1f));
            var flameSize = new AnimationCurve(new Keyframe(0f, 0.75f), new Keyframe(0.25f, 1f), new Keyframe(1f, 0.2f));

            fire.smokeLayer = Layer(root, "Smoke", smoke, -1, ps =>
            {
                Col(ps, new[] { (0f, new Color(0.36f, 0.33f, 0.4f)), (1f, new Color(0.3f, 0.28f, 0.34f)) },
                        new[] { (0f, 0f), (0.2f, 0.32f), (0.7f, 0.26f), (1f, 0f) });
                SizeCurve(ps, new AnimationCurve(new Keyframe(0f, 0.55f), new Keyframe(1f, 1.5f)));
                Custom(ps, dissolveSmoke);
                Noise(ps, 0.5f, 0.4f);
                Rot(ps, 40f);
            });
            fire.red = Layer(root, "Red", flameAlpha, 0, ps =>
            {
                Col(ps, new[] { (0f, new Color(1f, 0.2f, 0.08f)), (0.5f, new Color(0.8f, 0.08f, 0.04f)), (1f, new Color(0.08f, 0.015f, 0.01f)) },
                        new[] { (0f, 1f), (1f, 1f) });           // opaque inside the dissolve edge: clean colour bands
                SizeCurve(ps, flameSize);
                Custom(ps, dissolveFlame);
                Noise(ps, 1.1f, 0.8f);
                Upright(ps);
            });
            fire.orange = Layer(root, "Orange", flameAlpha, 1, ps =>
            {
                Col(ps, new[] { (0f, new Color(1f, 0.5f, 0.1f)), (0.6f, new Color(1f, 0.3f, 0.06f)), (1f, new Color(0.6f, 0.1f, 0.03f)) },
                        new[] { (0f, 1f), (1f, 1f) });
                SizeCurve(ps, flameSize);
                Custom(ps, dissolveFlame);
                Noise(ps, 1.1f, 0.8f);
                Upright(ps);
            });
            fire.yellow = Layer(root, "Yellow", flameAdd, 2, ps =>
            {
                // white-yellow at the base -> yellow -> orange, low alpha so overlaps never stack into flat white disks
                Col(ps, new[] { (0f, new Color(1f, 0.95f, 0.75f)), (0.45f, new Color(1f, 0.8f, 0.3f)), (1f, new Color(1f, 0.5f, 0.12f)) },
                        new[] { (0f, 0.6f), (0.5f, 0.45f), (1f, 0f) });   // fades out instead of crumbling into flecks
                SizeCurve(ps, flameSize);
                Custom(ps, dissolveFlame);
                Noise(ps, 1.1f, 0.8f);
                Upright(ps);
            });
            fire.core = Layer(root, "Core", coreMat, 3, ps =>
            {
                var m = ps.main;
                m.startRotation = 0f;
                Col(ps, new[] { (0f, Color.white), (1f, new Color(1f, 0.85f, 0.5f)) }, new[] { (0f, 0f), (0.25f, 1f), (0.7f, 0.7f), (1f, 0f) });
                SizeCurve(ps, new AnimationCurve(new Keyframe(0f, 0.8f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0.6f)));
                Custom(ps, AnimationCurve.Constant(0f, 1f, 0f));
                var n = ps.noise; n.enabled = false;
            });
            fire.embers = Layer(root, "Embers", ember, 4, ps =>
            {
                var m = ps.main;
                m.gravityModifier = -0.04f;
                m.startRotation = 0f;
                Col(ps, new[] { (0f, new Color(1f, 0.62f, 0.22f)), (0.4f, new Color(1f, 0.4f, 0.1f)), (1f, new Color(0.9f, 0.15f, 0.04f)) },
                        new[] { (0f, 0f), (0.05f, 1f), (0.7f, 0.9f), (1f, 0f) });
                SizeCurve(ps, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.35f)));
                Custom(ps, AnimationCurve.Constant(0f, 1f, 0f));
                Noise(ps, 1.4f, 0.6f);
                var v = ps.velocityOverLifetime;
                v.x = new ParticleSystem.MinMaxCurve(-0.25f, 0.25f);
                v.z = new ParticleSystem.MinMaxCurve(-0.25f, 0.25f);
            });
            fire.glow = Layer(root, "Glow", glow, 5, ps =>
            {
                var m = ps.main;
                m.startLifetime = new ParticleSystem.MinMaxCurve(0.6f, 1f);
                m.startRotation = 0f;
                var e = ps.emission; e.rateOverTime = 5f;
                var sh = ps.shape; sh.enabled = false;
                Col(ps, new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 0f), (0.4f, 1f), (1f, 0f) });
                Custom(ps, AnimationCurve.Constant(0f, 1f, 0f));
                var v = ps.velocityOverLifetime; v.enabled = false;
                var n = ps.noise; n.enabled = false;
            });
            fire.groundGlow = Layer(root, "GroundGlow", groundGlow, -2, ps =>
            {
                var m = ps.main;
                m.startLifetime = new ParticleSystem.MinMaxCurve(1f, 1.4f);
                m.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                var e = ps.emission; e.rateOverTime = 3f;
                var sh = ps.shape; sh.enabled = false;
                Col(ps, new[] { (0f, Color.white), (1f, Color.white) }, new[] { (0f, 0f), (0.4f, 1f), (1f, 0f) });
                Custom(ps, AnimationCurve.Constant(0f, 1f, 0f));
                var v = ps.velocityOverLifetime; v.enabled = false;
                var n = ps.noise; n.enabled = false;
                var r = ps.GetComponent<ParticleSystemRenderer>();
                r.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            });
            fire.flicker = Layer(root, "FlickerLight", glow, 6, ps =>
            {
                var m = ps.main;
                m.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.5f);
                m.startSize = 0.01f;
                // the light takes the particle colour (rgb); alpha 0 keeps the carrier particle itself invisible
                m.startColor = new ParticleSystem.MinMaxGradient(new Color(1f, 0.5f, 0.18f, 0f), new Color(1f, 0.66f, 0.3f, 0f));
                var e = ps.emission; e.rateOverTime = 8f;
                var v = ps.velocityOverLifetime; v.enabled = false;
                var n = ps.noise; n.enabled = false;
                var c = ps.colorOverLifetime; c.enabled = false;
                var l = ps.lights;
                l.enabled = true;
                l.light = lightPrefab;
                l.ratio = 1f;
                l.maxLights = 2;
                l.useParticleColor = true;
                l.sizeAffectsRange = false;
                l.alphaAffectsIntensity = false;
                l.useRandomDistribution = false;
                l.intensity = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.65f), new Keyframe(0.35f, 1f), new Keyframe(1f, 0.7f)));
                l.range = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.85f), new Keyframe(0.5f, 1f), new Keyframe(1f, 0.9f)));
                // (the renderer stays enabled: the Lights module only runs for rendered systems)
            });

            fire.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            Debug.Log("[StylizedFire] prefab written to " + PrefabPath);
        }

        // ---- helpers ----------------------------------------------------------------------------------------------

        static Material Mat(Shader shader, string name, bool additive, System.Action<Material> set)
        {
            string path = $"{Root}/Materials/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool fresh = !m;
            if (fresh) m = new Material(shader) { name = name };
            m.shader = shader;
            // start from the shader defaults each rebuild, so the builder is the one source of truth
            foreach (var p in new[] { "_MaskPower", "_MaskShape", "_MaskDistort", "_NoiseScale", "_VoronoiDensity", "_VoronoiMix", "_VoronoiAngleSpeed", "_NoiseMul", "_NoiseAdd",
                                      "_NoiseAmount", "_TwirlStrength", "_DistortScale", "_DistortStrength", "_DissolveBias", "_EdgeSoft", "_Intensity", "_SoftDistance" })
            {
                int i = shader.FindPropertyIndex(p);
                if (i >= 0) m.SetFloat(p, shader.GetPropertyDefaultFloatValue(i));
            }
            foreach (var p in new[] { "_NoiseScroll", "_TwirlSpeed", "_DistortScroll", "_Tint" })
            {
                int i = shader.FindPropertyIndex(p);
                if (i >= 0) m.SetVector(p, shader.GetPropertyDefaultVectorValue(i));
            }
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", additive ? (float)BlendMode.One : (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_Additive", additive ? 1f : 0f);
            m.renderQueue = (int)RenderQueue.Transparent;
            set(m);
            if (fresh) { Directory.CreateDirectory(Path.GetDirectoryName(path)); AssetDatabase.CreateAsset(m, path); }
            else EditorUtility.SetDirty(m);
            return m;
        }

        static ParticleSystem Layer(GameObject root, string name, Material mat, int order, System.Action<ParticleSystem> set)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var m = ps.main;
            m.loop = true;
            m.prewarm = true;
            m.playOnAwake = true;
            m.duration = 5f;
            m.startSpeed = 0f;
            m.simulationSpace = ParticleSystemSimulationSpace.World;
            m.scalingMode = ParticleSystemScalingMode.Local;
            m.maxParticles = 800;
            m.startColor = Color.white;
            m.startRotation = new ParticleSystem.MinMaxCurve(-Mathf.PI * 2f, Mathf.PI * 2f);
            var v = ps.velocityOverLifetime;
            v.enabled = true;
            v.space = ParticleSystemSimulationSpace.World;
            v.x = new ParticleSystem.MinMaxCurve(-0.1f, 0.1f);
            v.y = new ParticleSystem.MinMaxCurve(1f, 1.5f);
            v.z = new ParticleSystem.MinMaxCurve(-0.1f, 0.1f);
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.alignment = ParticleSystemRenderSpace.View;
            r.sharedMaterial = mat;
            r.sortMode = ParticleSystemSortMode.YoungestInFront;
            r.sortingOrder = order;
            r.minParticleSize = 0f;
            r.maxParticleSize = 5f;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.SetActiveVertexStreams(new List<ParticleSystemVertexStream>
            {
                ParticleSystemVertexStream.Position, ParticleSystemVertexStream.Color,
                ParticleSystemVertexStream.UV, ParticleSystemVertexStream.Custom1XY,
            });
            set(ps);
            return ps;
        }

        static void Col(ParticleSystem ps, (float t, Color c)[] colours, (float t, float a)[] alphas)
        {
            var c = ps.colorOverLifetime;
            c.enabled = true;
            var g = new Gradient();
            var ck = new GradientColorKey[colours.Length];
            for (int i = 0; i < colours.Length; i++) ck[i] = new GradientColorKey(colours[i].c, colours[i].t);
            var ak = new GradientAlphaKey[alphas.Length];
            for (int i = 0; i < alphas.Length; i++) ak[i] = new GradientAlphaKey(alphas[i].a, alphas[i].t);
            g.SetKeys(ck, ak);
            c.color = new ParticleSystem.MinMaxGradient(g);
        }

        static void SizeCurve(ParticleSystem ps, AnimationCurve curve)
        {
            var s = ps.sizeOverLifetime;
            s.enabled = true;
            s.size = new ParticleSystem.MinMaxCurve(1f, curve);
        }

        static void Custom(ParticleSystem ps, AnimationCurve dissolve)
        {
            var cd = ps.customData;
            cd.enabled = true;
            cd.SetMode(ParticleSystemCustomData.Custom1, ParticleSystemCustomDataMode.Vector);
            cd.SetVectorComponentCount(ParticleSystemCustomData.Custom1, 2);
            cd.SetVector(ParticleSystemCustomData.Custom1, 0, new ParticleSystem.MinMaxCurve(1f, dissolve));
            cd.SetVector(ParticleSystemCustomData.Custom1, 1, new ParticleSystem.MinMaxCurve(-1f, 1f));
        }

        static void Noise(ParticleSystem ps, float frequency, float scroll)
        {
            var n = ps.noise;
            n.enabled = true;
            n.frequency = frequency;
            n.scrollSpeed = scroll;
            n.octaveCount = 1;
            n.quality = ParticleSystemNoiseQuality.Medium;
            n.damping = true;
        }

        /// Tongues keep their tips up: a small random lean and a slow sway instead of the full +-360 deg spin.
        static void Upright(ParticleSystem ps)
        {
            var m = ps.main;
            m.startRotation = new ParticleSystem.MinMaxCurve(-0.3f, 0.3f);
            Rot(ps, 18f);
        }

        static void Rot(ParticleSystem ps, float degPerSec)
        {
            var r = ps.rotationOverLifetime;
            r.enabled = true;
            r.z = new ParticleSystem.MinMaxCurve(-degPerSec * Mathf.Deg2Rad, degPerSec * Mathf.Deg2Rad);
        }
    }
}



