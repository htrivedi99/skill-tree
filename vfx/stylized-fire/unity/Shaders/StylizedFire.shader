// Stylized fire particle shader (written as HLSL so it builds headless).
// Node for node:
//   mask (soft circle, the "default particle", optionally a teardrop) x noise (Simple Noise blended with Voronoi)
//   noise UVs go through a Twirl (strength property, offset scrolling over time) after a UV distortion by a second
//   scrolling Simple Noise (remapped to -1..1, times a strength)
//   Step(edge = dissolve) on mask x noise gives the hard dissolve edge (antialiased with fwidth so it never stair-steps)
//   vertex colour x intensity (x2 by default) is the output colour; vertex alpha multiplies the result.
// Custom vertex streams (ParticleSystemRenderer): Position, Color, UV, Custom1.xyzw ->
//   TEXCOORD0.xy = uv, TEXCOORD0.z = Custom1.x = dissolve over lifetime, TEXCOORD0.w = Custom1.y = random -1..1
//   (added to the noise offsets so no two particles share a pattern).
// One shader for both blends: _SrcBlend/_DstBlend = SrcAlpha/OneMinusSrcAlpha (alpha) or SrcAlpha/One (additive).
Shader "StylizedFireKit/StylizedFire"
{
    Properties
    {
        [Header(Mask)]
        _MaskPower ("Mask falloff power", Range(0.2, 4)) = 1.0
        _MaskShape ("Shape (0 circle, 1 flame tongue)", Range(0, 1)) = 0
        _MaskDistort ("Outline warp by the distortion noise", Range(0, 0.5)) = 0
        [Header(Noise)]
        _NoiseScale ("Simple noise scale", Float) = 7
        _VoronoiDensity ("Voronoi cell density", Float) = 4
        _VoronoiMix ("Voronoi share (0 simple, 1 voronoi)", Range(0, 1)) = 0.5
        _NoiseScroll ("Noise scroll (xy)", Vector) = (0, -0.6, 0, 0)
        _VoronoiAngleSpeed ("Voronoi angle speed", Float) = 2.5
        _NoiseMul ("Noise multiply", Float) = 1.45
        _NoiseAdd ("Noise add", Float) = -0.02
        _NoiseAmount ("Noise amount (0 = plain mask)", Range(0, 1)) = 1
        [Header(Twirl)]
        _TwirlStrength ("Twirl strength", Float) = 4
        _TwirlSpeed ("Twirl offset speed (xy)", Vector) = (0.05, -0.35, 0, 0)
        [Header(Distortion)]
        _DistortScale ("Distortion noise scale", Float) = 5
        _DistortStrength ("Distortion strength", Float) = 0.2
        _DistortScroll ("Distortion scroll (xy)", Vector) = (0.1, -0.8, 0, 0)
        [Header(Dissolve)]
        _DissolveBias ("Dissolve bias (added to Custom1.x)", Range(-1, 1)) = 0
        _EdgeSoft ("Edge softness (0 = hard step)", Range(0, 0.5)) = 0
        [Header(Colour)]
        [HDR] _Tint ("Tint", Color) = (1, 1, 1, 1)
        _Intensity ("Intensity (vertex colour x)", Float) = 2
        _SoftDistance ("Soft particle distance (0 = off)", Float) = 0.25
        [Header(Blend)]
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst blend", Float) = 10
        _Additive ("Additive (fog to black)", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" "PreviewType" = "Plane" }

        Pass
        {
            Name "StylizedFire"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _MaskPower, _MaskShape, _MaskDistort;
                float _NoiseScale, _VoronoiDensity, _VoronoiMix, _VoronoiAngleSpeed, _NoiseMul, _NoiseAdd, _NoiseAmount;
                float4 _NoiseScroll, _TwirlSpeed, _DistortScroll;
                float _TwirlStrength, _DistortScale, _DistortStrength;
                float _DissolveBias, _EdgeSoft;
                float4 _Tint;
                float _Intensity, _SoftDistance, _Additive;
                float _SrcBlend, _DstBlend;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float4 color : COLOR;
                float4 uv0 : TEXCOORD0;     // xy uv, z dissolve (Custom1.x), w random (Custom1.y)
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 color : COLOR;
                float4 uv0 : TEXCOORD0;
                float4 screenPos : TEXCOORD1;
                float fog : TEXCOORD2;
                UNITY_VERTEX_OUTPUT_STEREO
            };

            // ---- Shader Graph node functions (Simple Noise, Voronoi, Twirl), as Unity generates them ----------------
            inline float sg_rand(float2 uv) { return frac(sin(dot(uv, float2(12.9898, 78.233))) * 43758.5453); }
            inline float sg_valueNoise(float2 uv)
            {
                float2 i = floor(uv), f = frac(uv);
                f = f * f * (3.0 - 2.0 * f);
                float r0 = sg_rand(i), r1 = sg_rand(i + float2(1, 0)), r2 = sg_rand(i + float2(0, 1)), r3 = sg_rand(i + float2(1, 1));
                return lerp(lerp(r0, r1, f.x), lerp(r2, r3, f.x), f.y);
            }
            float SimpleNoise(float2 uv, float scale)
            {
                float t = 0.0;
                t += sg_valueNoise(uv * scale) * 0.125;
                t += sg_valueNoise(uv * scale * 0.5) * 0.25;
                t += sg_valueNoise(uv * scale * 0.25) * 0.5;
                return t;
            }
            inline float2 sg_voronoiVec(float2 uv, float offset)
            {
                float2x2 m = float2x2(15.27, 47.63, 99.41, 89.98);
                uv = frac(sin(mul(uv, m)) * 46839.32);
                return float2(sin(uv.y * offset) * 0.5 + 0.5, cos(uv.x * offset) * 0.5 + 0.5);
            }
            float Voronoi(float2 uv, float angleOffset, float density)
            {
                float2 g = floor(uv * density), f = frac(uv * density);
                float best = 8.0;
                [unroll] for (int y = -1; y <= 1; y++)
                [unroll] for (int x = -1; x <= 1; x++)
                {
                    float2 lattice = float2(x, y);
                    float d = distance(lattice + sg_voronoiVec(lattice + g, angleOffset), f);
                    best = min(best, d);
                }
                return best;
            }
            float2 Twirl(float2 uv, float2 centre, float strength, float2 offset)
            {
                float2 d = uv - centre;
                float a = strength * length(d);
                float s, c; sincos(a, s, c);
                return float2(c * d.x - s * d.y, s * d.x + c * d.y) + centre + offset;
            }

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_INITIALIZE_VERTEX_OUTPUT_STEREO(o);
                VertexPositionInputs p = GetVertexPositionInputs(v.positionOS.xyz);
                o.positionCS = p.positionCS;
                o.screenPos = ComputeScreenPos(p.positionCS);
                o.color = v.color;
                o.uv0 = v.uv0;
                o.fog = ComputeFogFactor(p.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = i.uv0.xy;
                float dissolve = saturate(i.uv0.z + _DissolveBias);
                float rnd = i.uv0.w;
                float t = _Time.y;

                // UV distortion: a second scrolling simple noise, remapped to -1..1, times strength
                float2 duv = uv + _DistortScroll.xy * t + rnd * float2(3.1, 1.7);
                float dn = SimpleNoise(duv, _DistortScale) * 2.0 - 1.0;
                float dn2 = SimpleNoise(duv + float2(5.2, 1.3), _DistortScale) * 2.0 - 1.0;
                float2 nuv = uv + dn * _DistortStrength;

                // mask: the default particle (soft circle) or a flame tongue (round base, widest at ~30% height, pointed
                // top), its outline warped by the same noise (more towards the tip) so each silhouette is a lick
                float2 muv = uv + float2(dn, dn2) * _MaskDistort * saturate(uv.y + 0.25);
                float2 p = muv - 0.5;
                float circle = saturate(1.0 - length(p) * 2.0);
                float ty = saturate(muv.y);
                float halfW = 0.47 * sin(PI * pow(ty, 0.6)) + 1e-3;
                float tongue = saturate(1.0 - abs(p.x) / halfW) * smoothstep(0.0, 0.12, ty) * smoothstep(1.0, 0.85, ty);
                float mask = pow(lerp(circle, tongue, _MaskShape), _MaskPower);

                // twirl around the centre, its offset scrolling over time (plus the per-particle random offset)
                nuv = Twirl(nuv, 0.5, _TwirlStrength, _TwirlSpeed.xy * t + rnd * float2(1.3, 2.9));

                float sn = SimpleNoise(nuv + _NoiseScroll.xy * t, _NoiseScale);
                float vn = Voronoi(nuv + _NoiseScroll.xy * t * 0.5, _VoronoiAngleSpeed * t + rnd * 6.0, _VoronoiDensity);
                float n = lerp(sn, vn, _VoronoiMix);
                n = saturate(n * _NoiseMul + _NoiseAdd);
                float value = mask * lerp(1.0, n, _NoiseAmount);

                // Step(dissolve, value), antialiased: one screen pixel of ramp (or _EdgeSoft when asked for a soft edge)
                // (the ramp starts at the threshold, so a zero mask is always fully transparent, even with a soft edge)
                float w = max(_EdgeSoft, fwidth(value) * 1.5) + 1e-4;
                float a = saturate((value - dissolve) / w);
                if (dissolve >= 0.999) a = 0;

                // soft particles against the depth buffer (ground contact)
                if (_SoftDistance > 0)
                {
                    float2 suv = i.screenPos.xy / i.screenPos.w;
                    float scene = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                    float self = LinearEyeDepth(i.positionCS.z, _ZBufferParams);
                    a *= saturate((scene - self) / _SoftDistance);
                }

                half3 c = i.color.rgb * _Tint.rgb * _Intensity;
                a *= i.color.a * _Tint.a;
                c = _Additive > 0.5 ? MixFogColor(c, half3(0, 0, 0), i.fog) : MixFog(c, i.fog);
                return half4(c, a);
            }
            ENDHLSL
        }
    }
}



