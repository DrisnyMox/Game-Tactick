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
                if (_MuzzleStyle > 2.5 && _MuzzleStyle < 3.5)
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
                float quadEdgeFade = smoothstep(1.0, 0.80, across);

                float muzzleFade = smoothstep(0.03, 0.22, worldAlong);
                float endFade = smoothstep(_HeadDist + 0.015, max(0.0, _HeadDist - 0.05), worldAlong);

                // У дробины плотная светлая головка и сужающийся тёплый хвост. Дым выпускается отдельно.
                if (_MuzzleStyle > 3.5)
                {
                    float grain = ValueNoise(float2(worldAlong * 5.3 + _ShotSeed * 0.39, acrossSigned * 3.6 + _Age * 6.0));
                    float fromHead = _CoreHeadDist - worldAlong;
                    float phase = saturate(1.0 - fromHead / max(_CoreLength, 0.05));
                    half mask = smoothstep(0.03, 0.63, phase) * smoothstep(-0.01, 0.18, fromHead)
                              * lerp(0.71, 1.0, grain) * muzzleFade * endFade * quadEdgeFade;
                    float tip = smoothstep(0.59, 0.92, phase);
                    float coreRadius = max(lerp(0.008, 0.039, tip), lerp(1.10, 1.90, tip) * pxMeters);
                    float glowRadius = max(lerp(0.038, 0.077, tip), lerp(1.85, 3.25, tip) * pxMeters);
                    float glowAcross = acrossMeters / glowRadius;
                    half core = AaBand(acrossMeters, coreRadius, pxMeters, 1.0) * mask;
                    half glow = exp2(-3.8 * glowAcross * glowAcross) * mask;

                    half3 ember = lerp(_BaseColor.rgb * 0.56, half3(4.1, 3.45, 2.66), tip);
                    half3 light = (ember * core * 0.83 + _BaseColor.rgb * glow * lerp(0.24, 0.40, tip)) * _CoreBoost;
                    half coverage = saturate(core * 0.76 + glow * 0.30);
                    return half4(light * visibility, coverage * visibility);
                }

                bool siege = _MuzzleStyle > 1.5;
                bool carbine = _MuzzleStyle > 0.5 && _MuzzleStyle < 1.5;

                // --- Спиральная кинематика реактивного снаряда (как у болтов из Space Marine) ---
                float expand = saturate(_Age / max(_WakeDuration, 0.05));
                float expandSqrt = sqrt(expand);
                float physSmokeR = lerp(siege ? 0.025 : (carbine ? 0.019 : 0.021),
                                        siege ? 0.128 : (carbine ? 0.095 : 0.108),
                                        expandSqrt);
                float smokeRadiusM = max(physSmokeR, 2.8 * pxMeters);

                float noiseFreq = siege ? 2.1 : 2.5;
                float nWave = Fbm2(float2(worldAlong * noiseFreq - _Age * 0.75 + _ShotSeed, acrossSigned * 1.4 + _ShotSeed * 0.7));
                float nFiber = Fbm2(float2(worldAlong * (noiseFreq * 1.95) + 5.7, acrossSigned * 3.6 - _Age * 1.35 + _ShotSeed));
                float nEddy = Fbm2(float2(worldAlong * (noiseFreq * 3.8) - _Age * 1.9 + 11.3, acrossSigned * 2.5 + _ShotSeed));

                // На больших дистанциях глушим амплитуду спирали, чтобы избежать стробирования/муара в пиксель.
                float helixDetail = saturate(physSmokeR / max(pxMeters * 1.6, 1e-4));
                float spinFreq = siege ? 3.4 : (carbine ? 3.8 : 3.2);
                // Шум сбивает ровную синусоиду, превращая «зигзаг» в живой срывающийся вихрь вращающегося снаряда.
                float helixPhase = worldAlong * spinFreq + (nWave - 0.5) * 3.8 - _Age * (siege ? 8.0 : 5.2) + _ShotSeed * 6.283;
                float helixAmp = lerp(0.10, siege ? 0.30 : 0.25, expandSqrt) * lerp(0.45, 1.35, nFiber);
                float helixOffset = sin(helixPhase) * smokeRadiusM * helixAmp * helixDetail;
                float helixRidge = lerp(1.0, 0.78 + 0.22 * cos(helixPhase), helixDetail);

                // --- Реактивный болт / осадный снаряд: плотная яркая головка + пламенный хвост сопла ---
                float distBehind = _CoreHeadDist - worldAlong;
                float coreLen = max(_CoreLength, 0.05);
                float coreU = saturate(1.0 - distBehind / coreLen);
                float coreMask = smoothstep(0.0, 0.07, coreU)
                               * smoothstep(-0.02, 0.04, distBehind)
                               * smoothstep(_HeadDist + 0.01, max(0.0, _HeadDist - 0.03), worldAlong)
                               * muzzleFade;

                float jetNoise = Fbm2(float2(worldAlong * 6.5 - _Age * 48.0 + _ShotSeed, acrossSigned * 2.2));
                // Впереди плотное ядро боеголовки (coreU > 0.62), сзади — пульсирующий реактивный факел.
                float boltHead = smoothstep(0.55, 0.90, coreU) * lerp(1.0, 0.36, smoothstep(0.92, 1.0, coreU));
                float jetTail = lerp(0.32, 0.92, smoothstep(0.0, 0.70, coreU)) * lerp(0.75, 1.15, jetNoise);
                float bulletShape = max(jetTail, (siege ? 1.45 : 1.25) * boltHead);

                float baseCoreR = siege ? 0.010 : (carbine ? 0.0058 : 0.0070);
                float physCoreR = max(baseCoreR * bulletShape, 1e-4);
                float coreRadiusM = max(physCoreR, (siege ? 1.55 : 1.30) * pxMeters);
                float coreEnergy = pow(saturate(physCoreR / coreRadiusM), 0.32);
                // С лёгким смещением спирали в хвосте факела, тогда как сам снаряд спереди летит ровно по оси.
                float coreAcrossM = abs(acrossSigned * localHalfWidth + helixOffset * 0.26 * (1.0 - boltHead));
                half coreDensity = AaBand(coreAcrossM, coreRadiusM, pxMeters, 1.0) * coreEnergy * coreMask * quadEdgeFade;

                float baseGlowR = siege ? 0.030 : (carbine ? 0.017 : 0.021);
                float physGlowR = baseGlowR * lerp(0.50, 1.05, boltHead * 0.6 + coreU * 0.4);
                float glowRadiusM = max(physGlowR, (siege ? 3.3 : 2.7) * pxMeters);
                float glowNorm = coreAcrossM / glowRadiusM;
                float glowEnergy = pow(saturate(physGlowR / glowRadiusM), 0.28);
                half glowDensity = exp2(-3.1 * glowNorm * glowNorm) * glowEnergy
                                 * lerp(0.45, 1.0, smoothstep(0.05, 0.75, coreU)) * coreMask * quadEdgeFade;

                if (siege)
                {
                    float plasmaSpin = 0.65 + 0.35 * sin(worldAlong * 9.5 - _Age * 68.0 + acrossSigned * 4.5 + _ShotSeed);
                    coreDensity *= lerp(plasmaSpin, 1.0, smoothstep(0.65, 0.92, coreU));
                    glowDensity *= lerp(plasmaSpin, 1.0, 0.45);
                }

                // --- Рваный, слоистый инверсионный шлейф дыма ---
                float totalShiftM = helixOffset + (nWave - 0.5) * smokeRadiusM * (0.28 + 0.58 * expand);
                float wavyMeters = abs(acrossSigned * localHalfWidth + totalShiftM);

                // Свежий шлейф плотный и волокнистый, к концу жизни распадается на отдельные дымные барашки.
                float smokeStructure = nFiber * 0.60 + nEddy * 0.40;
                float wisp = smoothstep(0.44 - _WakeAlpha * 0.76, 1.02 - _WakeAlpha * 0.66, smokeStructure * 0.84 + 0.28)
                           * lerp(0.76, 1.16, helixRidge);
                float behindHead = smoothstep(_HeadDist, max(0.0, _HeadDist - 0.32), worldAlong);
                float tailFade = smoothstep(_TailDist, _TailDist + min(0.55, 0.20 * max(_HeadDist - _TailDist, 0.01)), worldAlong);

                half smokeDensity = SoftSmokeBand(wavyMeters, smokeRadiusM, pxMeters)
                                  * quadEdgeFade * wisp * _WakeAlpha * _SmokeOpacity
                                  * behindHead * muzzleFade * tailFade * endFade;

                float hotTip = smoothstep(0.52, 0.90, coreU) * smoothstep(coreRadiusM * 1.45, 0.0, coreAcrossM);
                half3 tipColor = siege ? half3(4.0, 2.4, 3.8) : half3(4.2, 3.7, 2.8);
                half3 jetTailColor = siege
                    ? half3(2.05, 0.55, 0.85)
                    : lerp(half3(2.2, 0.62, 0.14), _BaseColor.rgb, smoothstep(0.15, 0.70, coreU));
                half3 bodyColor = lerp(jetTailColor, _BaseColor.rgb * 1.25, smoothstep(0.35, 0.82, coreU));
                if (siege)
                {
                    float coralBlend = smoothstep(2.2, 0.15, worldAlong);
                    half3 coralCore = half3(2.95, 0.92, 0.66);
                    bodyColor = lerp(lerp(half3(2.0, 0.52, 0.88), _BaseColor.rgb, smoothstep(0.25, 0.85, coreU)), coralCore, coralBlend * 0.58);
                }

                half3 coreLight = lerp(bodyColor, tipColor, hotTip * 0.88) * coreDensity * _CoreBoost;
                half3 glowLight = _BaseColor.rgb * glowDensity * (siege ? 0.80 : 0.62) * _CoreBoost;

                // Двухтоновый дым (тёмная пороховая кайма + светлый пепельный гребень) читается и на ярком песке, и в тени.
                float smokeEdgeProfile = smoothstep(smokeRadiusM * 1.05, smokeRadiusM * 0.28, wavyMeters);
                float exhaustWakeHeat = saturate(1.0 - max(0.0, distBehind - coreLen * 0.65) / 2.8)
                                      * smoothstep(-0.02, 0.05, distBehind) * saturate(1.0 - _Age * 3.2);
                float muzzleSmokeGlow = smoothstep(2.4, 0.15, worldAlong) * saturate(1.0 - _Age * 5.0);
                float smokeIgnite = max(exhaustWakeHeat, muzzleSmokeGlow * 0.65);

                half3 outerSoot = _SmokeColor.rgb * 0.52;
                half3 innerAsh = siege ? _SmokeColor.rgb * 1.32 : lerp(_SmokeColor.rgb * 1.15, half3(0.76, 0.74, 0.72), 0.55);
                half3 shadedSmoke = lerp(outerSoot, innerAsh, smokeEdgeProfile * lerp(0.65, 1.0, nFiber));
                half3 engineGlowTint = siege ? half3(1.55, 0.55, 2.2) : half3(2.2, 1.05, 0.35);
                half3 warmSmoke = lerp(shadedSmoke, engineGlowTint * 0.55, saturate(smokeIgnite * 0.55 + (1.0 - expand * 3.2) * 0.16));
                half3 smokeLight = warmSmoke * smokeDensity;

                // Искры недогоревшего пороха / плазмы вдоль спирального реактивного коридора.
                float sparkFade = siege ? saturate(1.0 - expand * 1.55) : saturate(1.0 - _Age * 3.4);
                float sparkSample = ValueNoise(float2(worldAlong * 9.5 + _ShotSeed * 3.7, acrossSigned * 6.0 - _Age * 3.2));
                float sparks = smoothstep(siege ? 0.76 : 0.83, 0.96, sparkSample) * sparkFade
                             * SoftSmokeBand(wavyMeters, smokeRadiusM * 0.82, pxMeters)
                             * quadEdgeFade * behindHead * muzzleFade * endFade;
                half3 sparkColor = siege ? half3(3.0, 1.05, 2.1) : half3(3.5, 1.60, 0.44);
                glowLight += sparkColor * sparks;

                half coverage = saturate(smokeDensity * 1.25 + glowDensity * 0.58 + coreDensity * 0.94 + sparks * 0.36) * visibility;
                half3 totalLight = (smokeLight + glowLight + coreLight) * visibility;
                return half4(totalLight, coverage);
            }
            ENDHLSL
        }
    }
}
