Shader "Game Tactick/Bullet Tracer"
{
    Properties
    {
        [MainColor][HDR] _BaseColor ("Glow tint", Color) = (3.2, 1.45, 0.35, 1)
        _SmokeColor ("Smoke tint", Color) = (0.62, 0.59, 0.56, 1)
        [HideInInspector] _MuzzleStyle ("Weapon style", Float) = 0
        [HideInInspector] _PathLength ("Path length", Float) = 20
        [HideInInspector] _TailDist ("Tail distance", Float) = 0
        [HideInInspector] _HeadDist ("Head distance", Float) = 20
        [HideInInspector] _CoreHeadDist ("Core head distance", Float) = 20
        [HideInInspector] _CoreLength ("Core length", Float) = 18
        [HideInInspector] _CoreBoost ("Core boost", Float) = 1
        [HideInInspector] _Age ("Age", Float) = 0
        [HideInInspector] _WakeDuration ("Wake duration", Float) = 0.55
        [HideInInspector] _WakeAlpha ("Wake alpha", Float) = 1
        [HideInInspector] _SmokeOpacity ("Smoke opacity", Float) = 0.56
        [HideInInspector] _StartBandWidth ("Start band width", Float) = 0.07
        [HideInInspector] _EndBandWidth ("End band width", Float) = 0.07
        [HideInInspector] _ShotSeed ("Shot seed", Float) = 0
    }
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "Queue"="Transparent" "RenderType"="Transparent" }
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
            #pragma editor_sync_compilation
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _BaseColor;
                half4 _SmokeColor;
                float _MuzzleStyle;
                float _PathLength;
                float _TailDist;
                float _HeadDist;
                float _CoreHeadDist;
                float _CoreLength;
                float _CoreBoost;
                float _Age;
                float _WakeDuration;
                float _WakeAlpha;
                float _SmokeOpacity;
                float _StartBandWidth;
                float _EndBandWidth;
                float _ShotSeed;
            CBUFFER_END

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float2 uv : TEXCOORD0;
                half fog : TEXCOORD1;
                half4 color : COLOR;
            };

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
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
                return 0.65 * ValueNoise(p) + 0.35 * ValueNoise(p * 2.13 + 7.4);
            }

            half AaBand(float dist, float halfWidth, float fw, float powerCurve)
            {
                float eff = max(halfWidth, fw * 0.90);
                half profile = smoothstep(eff + fw * 0.65, max(0.0, eff - fw * 0.65), dist);
                float ratio = saturate(halfWidth / max(eff, 1e-4));
                return profile * lerp(ratio, sqrt(ratio), powerCurve);
            }

            half SoftSmokeBand(float dist, float halfWidth, float fw)
            {
                float eff = max(halfWidth, fw * 1.15);
                float norm = dist / eff;
                half profile = exp2(-2.2 * norm * norm) * smoothstep(1.0, 0.38, norm);
                return profile * saturate(halfWidth / max(eff, 1e-4));
            }

            Varyings Vert(float4 position : POSITION, float2 uv : TEXCOORD0, half4 color : COLOR)
            {
                Varyings o;
                o.clip = TransformObjectToHClip(position.xyz);
                o.uv = uv;
                o.color = color;
                o.fog = ComputeFogFactor(o.clip.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float acrossSigned = i.uv.y * 2.0 - 1.0;
                float across = abs(acrossSigned);
                // Ширина одного пикселя в координатах ленты [-1..1] без складки на оси across = 0.
                float pxAcross = max(2.0 * length(float2(ddx(i.uv.y), ddy(i.uv.y))), 0.0025);
                half visibility = MixFogColor(half3(1, 1, 1), half3(0, 0, 0), i.fog).r;

                // Гранатомёт SunLauncher: TrailRenderer дуги янтарного снаряда (uv.x: 0 хвост -> 1 снаряд).
                if (_MuzzleStyle > 2.5)
                {
                    float along = saturate(i.uv.x);
                    float n = Fbm2(float2(along * 11.0 - _Time.y * 4.5, acrossSigned * 2.3));
                    float smokyAcross = abs(acrossSigned + (n - 0.5) * (1.0 - along) * 0.36);

                    float coreWidth = lerp(0.08, 0.28, along * along);
                    float haloWidth = lerp(0.28, 0.62, along);
                    float smokeWidth = lerp(0.95, 0.44, along);

                    half core = AaBand(across, coreWidth, pxAcross, 1.0) * smoothstep(0.18, 0.96, along);
                    half halo = exp2(-4.4 * (across / max(haloWidth, 0.05)) * (across / max(haloWidth, 0.05)))
                              * smoothstep(0.04, 0.85, along)
                              * smoothstep(1.0, 0.80, across);
                    half wisp = smoothstep(0.10, 0.72, n + 0.35 * along);
                    half smoke = SoftSmokeBand(smokyAcross, smokeWidth, pxAcross) * wisp * i.color.a
                               * smoothstep(0.0, 0.10, along) * smoothstep(1.0, 0.88, along);

                    half3 emberColor = lerp(half3(1.5, 0.45, 0.10), half3(3.2, 2.3, 1.05), along * along);
                    half3 smokeTint = half3(0.62, 0.46, 0.34);

                    half coverage = saturate(smoke * 0.78 + halo * 0.38 * i.color.a + core * 0.65 * i.color.a) * visibility;
                    half3 light = smokeTint * smoke * 0.75
                                + i.color.rgb * halo * 1.2 * i.color.a
                                + emberColor * core * 1.6 * i.color.a;
                    return half4(light * visibility, coverage);
                }

                float uAlong = saturate(i.uv.x);
                float worldAlong = lerp(_TailDist, _HeadDist, uAlong);
                // Локальная полуширина ленты в метрах: корректно отражает перспективу на обоих концах отрезка.
                float localHalfWidth = max(0.5 * lerp(_StartBandWidth, _EndBandWidth, uAlong), 1e-4);
                float acrossMeters = across * localHalfWidth;
                float pxMeters = max(pxAcross * localHalfWidth, 1e-4);
                // Плавный край полигона исключает прямые границы квада LineRenderer при широком свечении.
                float quadEdgeFade = smoothstep(1.0, 0.78, across);

                float muzzleFade = smoothstep(0.03, 0.22, worldAlong);
                float endFade = smoothstep(_HeadDist + 0.015, max(0.0, _HeadDist - 0.06), worldAlong);

                // --- Горячий сердечник пули / осадного болида ---
                float distBehind = _CoreHeadDist - worldAlong;
                float coreLen = max(_CoreLength, 0.05);
                float coreU = saturate(1.0 - distBehind / coreLen);
                float coreMask = smoothstep(0.0, 0.08, coreU)
                               * smoothstep(-0.02, 0.04, distBehind)
                               * smoothstep(_HeadDist + 0.01, max(0.0, _HeadDist - 0.04), worldAlong)
                               * muzzleFade;

                bool siege = _MuzzleStyle > 1.5;
                bool carbine = _MuzzleStyle > 0.5 && _MuzzleStyle < 1.5;

                float bulletShape = lerp(0.42, 1.0, smoothstep(0.0, 0.74, coreU))
                                  * lerp(1.0, 0.32, smoothstep(0.88, 1.0, coreU));
                if (siege)
                {
                    float spear = smoothstep(0.54, 0.90, coreU) * smoothstep(1.0, 0.91, coreU);
                    bulletShape = max(bulletShape * 0.80, 1.45 * spear);
                }

                // Реальный радиус сердечника в метрах у ствола без «мегафона», но не тоньше ~2.5 px вдали.
                float baseCoreR = siege ? 0.0095 : (carbine ? 0.0055 : 0.0065);
                float physCoreR = max(baseCoreR * bulletShape, 1e-4);
                float coreRadiusM = max(physCoreR, (siege ? 1.5 : 1.25) * pxMeters);
                float coreEnergy = pow(saturate(physCoreR / coreRadiusM), 0.32);
                half coreDensity = AaBand(acrossMeters, coreRadiusM, pxMeters, 1.0) * coreEnergy * coreMask * quadEdgeFade;

                float baseGlowR = siege ? 0.028 : (carbine ? 0.015 : 0.018);
                float physGlowR = baseGlowR * lerp(0.55, 1.0, coreU);
                float glowRadiusM = max(physGlowR, (siege ? 3.2 : 2.6) * pxMeters);
                float glowNorm = acrossMeters / glowRadiusM;
                float glowEnergy = pow(saturate(physGlowR / glowRadiusM), 0.28);
                half glowDensity = exp2(-3.2 * glowNorm * glowNorm) * glowEnergy
                                 * pow(max(coreU, 1e-4), 0.60) * coreMask * quadEdgeFade;

                if (siege)
                {
                    float helix = 0.66 + 0.34 * sin(worldAlong * 9.5 - _Age * 68.0 + acrossSigned * 4.5 + _ShotSeed);
                    coreDensity *= lerp(helix, 1.0, smoothstep(0.68, 0.92, coreU));
                    glowDensity *= lerp(helix, 1.0, 0.45);
                }

                // --- Воздушно-дымный остаточный шлейф (узкий у пули, расширяется в вихри) ---
                float expand = saturate(_Age / max(_WakeDuration, 0.05));
                float expandSqrt = sqrt(expand);
                float physSmokeR = lerp(siege ? 0.026 : (carbine ? 0.019 : 0.022),
                                        siege ? 0.115 : (carbine ? 0.082 : 0.095),
                                        expandSqrt);
                float smokeRadiusM = max(physSmokeR, 2.7 * pxMeters);

                float noiseFreq = siege ? 2.5 : 3.2;
                float n1 = Fbm2(float2(worldAlong * noiseFreq - _Age * 0.9 + _ShotSeed, acrossSigned * 1.7 + _ShotSeed * 0.7));
                float n2 = Fbm2(float2(worldAlong * (noiseFreq * 2.4) + 5.7, acrossSigned * 2.9 - _Age * 1.6 + _ShotSeed));

                float wavyMeters = abs(acrossSigned * localHalfWidth + (n1 - 0.5) * smokeRadiusM * (0.28 + 0.55 * expand));
                float wisp = smoothstep(0.52 - _WakeAlpha * 0.78, 1.08 - _WakeAlpha * 0.72, n2 * 0.76 + 0.34);
                float behindHead = smoothstep(_HeadDist, max(0.0, _HeadDist - 0.40), worldAlong);
                float tailFade = smoothstep(_TailDist, _TailDist + min(0.70, 0.22 * max(_HeadDist - _TailDist, 0.01)), worldAlong);

                half smokeDensity = SoftSmokeBand(wavyMeters, smokeRadiusM, pxMeters)
                                  * quadEdgeFade * wisp * _WakeAlpha * _SmokeOpacity
                                  * behindHead * muzzleFade * tailFade * endFade;

                float hotTip = smoothstep(0.58, 0.94, coreU) * smoothstep(coreRadiusM * 1.35, 0.0, acrossMeters);
                half3 tipColor = siege ? half3(3.8, 2.2, 3.6) : half3(3.8, 3.1, 2.1);
                half3 bodyColor = _BaseColor.rgb * (0.72 + 0.85 * coreU);
                if (siege)
                {
                    float coralBlend = smoothstep(2.2, 0.15, worldAlong);
                    half3 coralCore = half3(2.85, 0.90, 0.65);
                    bodyColor = lerp(lerp(half3(1.95, 0.50, 0.84), _BaseColor.rgb, smoothstep(0.25, 0.85, coreU)), coralCore, coralBlend * 0.60);
                }

                half3 coreLight = lerp(bodyColor, tipColor, hotTip * 0.84) * coreDensity * _CoreBoost;
                half3 glowLight = _BaseColor.rgb * glowDensity * (siege ? 0.78 : 0.62) * _CoreBoost;

                float smokeSpine = smoothstep(smokeRadiusM, 0.0, wavyMeters);
                half3 shadedSmoke = lerp(_SmokeColor.rgb * 0.88, _SmokeColor.rgb * 1.18, smokeSpine);
                half3 warmSmoke = lerp(shadedSmoke, _BaseColor.rgb * 0.42, saturate(1.0 - expand * 3.0) * 0.38);
                half3 smokeLight = warmSmoke * smokeDensity;

                if (siege)
                {
                    float sparks = smoothstep(0.75, 0.93, n2) * saturate(1.0 - expand * 1.45)
                                 * SoftSmokeBand(wavyMeters, smokeRadiusM * 0.85, pxMeters)
                                 * quadEdgeFade * behindHead * muzzleFade * endFade;
                    glowLight += half3(2.8, 1.0, 1.9) * sparks;
                }

                half coverage = saturate(smokeDensity * 1.18 + glowDensity * 0.58 + coreDensity * 0.92) * visibility;
                half3 totalLight = (smokeLight + glowLight + coreLight) * visibility;
                return half4(totalLight, coverage);
            }
            ENDHLSL
        }
    }
}
