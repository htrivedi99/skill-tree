using UnityEngine;
using UnityEngine.Rendering;


namespace StylizedFireKit
{
    /// <summary>
    /// The cozy campfire light: put it on the campfire root, next to a StylizedFire on a crossed log
    /// pile. It owns the scene key light: a warm shadow-casting point light from the fire
    /// that flickers (layered noise, a small wander so the log shadows breathe) and optionally a scene URP asset (a copy of
    /// the project's with additional-light shadows on, so the logs throw soft shadows across the ground).
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class CampfireLight : MonoBehaviour
    {
        public static CampfireLight I { get; private set; }

        public StylizedFire fire;
        public Light fireLight;
        [Tooltip("Optional warm fill (ground bounce) that flickers with the key.")]
        public Light fill;
        [Min(0f)] public float fillIntensity = 0.9f;
        [Tooltip("Applied on Awake (QualitySettings.renderPipeline): the project's URP asset with additional-light shadows on.")]
        public RenderPipelineAsset pipeline;
        [Min(0f)] public float lightIntensity = 5f;
        [Range(0f, 0.6f)] public float flicker = 0.22f;
        [Tooltip("How far the light wanders (m): moving shadows read as a live fire.")]
        [Min(0f)] public float wander = 0.08f;

        Vector3 lightBase;

        void Awake()
        {
            I = this;
            if (pipeline) QualitySettings.renderPipeline = pipeline;
            if (fireLight) lightBase = fireLight.transform.localPosition;
        }

        void OnDestroy() { if (I == this) I = null; }

        void Update()
        {
            if (!fireLight) return;
            float t = Time.time;
            // slow swell + mid flutter + fast crackle, kept in 0..1
            float n = Mathf.PerlinNoise(t * 1.3f, 0.3f) * 0.5f + Mathf.PerlinNoise(t * 4.7f, 2.1f) * 0.32f + Mathf.PerlinNoise(t * 13f, 5.7f) * 0.18f;
            fireLight.intensity = lightIntensity * (1f - flicker + 2f * flicker * n);
            if (fill) fill.intensity = fillIntensity * (1f - flicker + 2f * flicker * n);
            fireLight.transform.localPosition = lightBase + new Vector3(Mathf.PerlinNoise(t * 1.9f, 9f) - 0.5f, (Mathf.PerlinNoise(t * 2.6f, 3f) - 0.5f) * 0.6f, Mathf.PerlinNoise(t * 2.1f, 4f) - 0.5f) * (2f * wander);
        }
    }
}
