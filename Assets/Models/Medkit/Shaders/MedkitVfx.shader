// Процедурные эффекты использования аптечки (аэрозольный био-спрей, антиалиасинговые искры-плюсы,
// расширяющаяся волна импульса и вихревые ленты восстановления) для URP и WebGL.
Shader "Game Tactick/Medkit VFX"
{
    Properties
    {
        [MainColor][HDR] _BaseColor ("Core tint", Color) = (0.45, 2.45, 1.85, 1)
        _OuterColor ("Outer tint", Color) = (0.06, 0.72, 0.62, 1)
        _Mode ("Mode (0=Mist, 1=Spark, 2=Ring, 3=Ribbon)", Float) = 0
        _Softness ("Edge softness", Range(0.05, 1.0)) = 0.45
        _NoiseScale ("Turbulence scale", Float) = 3.2
        _ScrollSpeed ("Turbulence scroll", Float) = 1.6
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Blend One OneMinusSrcAlpha
            ColorMask RGB
            Cull Off
            ZWrite Off
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile_instancing
            #pragma editor_sync_compilation
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _OuterColor;
                float _Mode;
                float _Softness;
                float _NoiseScale;
                float _ScrollSpeed;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float2 uv : TEXCOORD0;
                half fog : TEXCOORD1;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(127.1, 311.7));
                p += dot(p, p + 34.45);
                return frac(p.x * p.y);
            }

            float ValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = Hash21(i);
                float b = Hash21(i + float2(1.0, 0.0));
                float c = Hash21(i + float2(0.0, 1.0));
                float d = Hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float Fbm2(float2 p)
            {
                return 0.65 * ValueNoise(p) + 0.35 * ValueNoise(p * 2.17 + 5.9);
            }

            half AaMask(float dist, float radius, float px)
            {
                float eff = max(radius, px * 0.9);
                return smoothstep(eff + px * 0.75, max(0.0, eff - px * 0.75), dist)
                     * saturate(radius / max(eff, 1e-4));
            }

            Varyings Vert(Attributes v)
            {
                Varyings o;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                o.clip = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                o.color = v.color;
                o.fog = ComputeFogFactor(o.clip.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float2 p = i.uv * 2.0 - 1.0;
                float r = length(p);
                float px = max(length(float2(ddx(p.x), ddy(p.y))), 0.004);
                half visibility = MixFogColor(half3(1, 1, 1), half3(0, 0, 0), i.fog).r;
                half4 vc = i.color;

                // Режим 3: вихревая био-лента (TrailRenderer / шлейф вдоль uv.x)
                if (_Mode > 2.5)
                {
                    float along = saturate(i.uv.x);
                    float across = abs(p.y);
                    float n = Fbm2(float2(along * 8.0 - _Time.y * _ScrollSpeed * 2.2, p.y * 2.1));
                    float wobble = abs(p.y + (n - 0.5) * 0.24 * (1.0 - along));
                    float halfW = lerp(0.18, 0.52, sin(along * 3.14159));
                    half core = AaMask(wobble, halfW * 0.34, px) * smoothstep(0.0, 0.25, along);
                    half halo = exp2(-3.8 * (wobble / max(halfW, 0.05)) * (wobble / max(halfW, 0.05)))
                              * smoothstep(1.0, 0.80, across);
                    half taper = smoothstep(0.0, 0.14, along) * smoothstep(1.0, 0.72, along);
                    half alpha = saturate((halo * 0.58 + core * 0.85) * taper * vc.a) * visibility;
                    half3 light = (_OuterColor.rgb * halo * 0.85 + _BaseColor.rgb * core * 1.45) * vc.rgb * taper * vc.a;
                    return half4(light * visibility, alpha);
                }

                // Мягкое затухание к границам биллборда исключает углы квада при свечении
                half edgeFade = smoothstep(1.0, 0.76, r);

                // Режим 2: расширяющееся био-кольцо импульса
                if (_Mode > 1.5)
                {
                    float angle = atan2(p.y, p.x);
                    float wave = Fbm2(float2(angle * 2.4 + _Time.y * 2.2, r * 4.5));
                    float ringRadius = 0.68 + (wave - 0.5) * 0.09;
                    float dRing = abs(r - ringRadius);
                    half ringCore = AaMask(dRing, 0.055, px);
                    half ringGlow = exp2(-6.5 * (dRing / 0.18) * (dRing / 0.18));
                    half innerWash = smoothstep(ringRadius, 0.15, r) * 0.18 * (0.6 + 0.4 * wave);
                    half alpha = saturate((ringCore * 0.90 + ringGlow * 0.55 + innerWash) * edgeFade * vc.a) * visibility;
                    half3 light = (_OuterColor.rgb * (ringGlow * 0.95 + innerWash) + _BaseColor.rgb * ringCore * 1.5)
                                * vc.rgb * edgeFade * vc.a;
                    return half4(light * visibility, alpha);
                }

                // Режим 1: чёткая антиалиасинговая искра-крестик / ромб с ореолом
                if (_Mode > 0.5)
                {
                    float2 ap = abs(p);
                    float crossArm = min(max(ap.x - 0.11, ap.y - 0.56), max(ap.y - 0.11, ap.x - 0.56));
                    half plus = smoothstep(px * 0.9, -px * 0.9, crossArm);
                    half diamond = AaMask(ap.x + ap.y, 0.38, px);
                    half core = max(plus * 0.95, diamond * 0.70);
                    half halo = exp2(-5.5 * r * r) * edgeFade;
                    half alpha = saturate((core * 0.92 + halo * 0.45) * vc.a) * visibility;
                    half3 light = (_OuterColor.rgb * halo * 0.9 + _BaseColor.rgb * core * 1.55) * vc.rgb * vc.a;
                    return half4(light * visibility, alpha);
                }

                // Режим 0: турбулентный био-туман / аэрозольное облако с волокнами
                float2 noiseUv = p * _NoiseScale + float2(0.0, -_Time.y * _ScrollSpeed);
                float n1 = Fbm2(noiseUv);
                float n2 = Fbm2(noiseUv * 1.85 + 3.7);
                float density = exp2(-2.7 * r * r / max(_Softness, 0.15)) * edgeFade;
                float wisp = smoothstep(0.18, 0.85, n1 * 0.65 + n2 * 0.35 + (1.0 - r) * 0.38);
                half mist = density * wisp;
                half hotCore = exp2(-5.8 * r * r) * (0.65 + 0.35 * n2);
                half3 tint = lerp(_OuterColor.rgb, _BaseColor.rgb, saturate(hotCore * 1.15 + wisp * 0.35));
                half alpha = saturate((mist * 0.78 + hotCore * 0.45) * vc.a) * visibility;
                half3 light = tint * (mist * 0.95 + hotCore * 0.85) * vc.rgb * vc.a;
                return half4(light * visibility, alpha);
            }
            ENDHLSL
        }
    }
}
