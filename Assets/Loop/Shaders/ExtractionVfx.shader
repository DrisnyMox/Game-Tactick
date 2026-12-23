// Процедурные эффекты точек эвакуации (тактическое кольцо периметра с дугой прогресса,
// вертикальный голографический барьер, объёмный френелевский луч-маяк, голограмма ядра,
// антиалиасинговые искры, вытянутые плазменные шлейфы и волна импульса) для URP и WebGL.
Shader "Game Tactick/Extraction VFX"
{
    Properties
    {
        [MainColor][HDR] _BaseColor ("Core / HDR tint", Color) = (0.48, 1.95, 1.22, 1)
        _OuterColor ("Outer / Glow tint", Color) = (0.08, 0.85, 0.50, 1)
        _Mode ("Mode (0=Ring,1=Curtain,2=Beam,3=Holo,4=Mote,5=Wave,6=Streak)", Float) = 0
        _Progress ("Extraction progress", Range(0.0, 1.0)) = 0
        _Activation ("Activation blend", Range(0.0, 1.0)) = 0
        _Pulse ("Sonar pulse phase", Range(0.0, 1.0)) = 0
        _Flash ("Climax flash", Range(0.0, 3.0)) = 0
        _NoiseScale ("Noise scale", Float) = 2.6
        _ScrollSpeed ("Scroll speed", Float) = 1.4
        _RingRadiusRatio ("Perimeter UV radius", Range(0.5, 0.98)) = 0.93023
    }

    SubShader
    {
        Tags
        {
            "RenderPipeline" = "UniversalPipeline"
            "Queue" = "Transparent+50"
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
                float _Progress;
                float _Activation;
                float _Pulse;
                float _Flash;
                float _NoiseScale;
                float _ScrollSpeed;
                float _RingRadiusRatio;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float2 uv : TEXCOORD0;
                half fog : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float3 posWS : TEXCOORD3;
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
                return 0.64 * ValueNoise(p) + 0.36 * ValueNoise(p * 2.19 + 4.7);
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
                o.posWS = TransformObjectToWorld(v.positionOS.xyz);
                o.clip = TransformWorldToHClip(o.posWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = v.uv;
                o.color = v.color;
                o.fog = ComputeFogFactor(o.clip.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half visibility = MixFogColor(half3(1, 1, 1), half3(0, 0, 0), i.fog).r;
                half4 vc = i.color;
                float2 p = i.uv * 2.0 - 1.0;
                float r = length(p);
                float px = max(length(float2(ddx(p.x), ddy(p.y))), 0.0025);
                float3 viewDir = normalize(GetWorldSpaceViewDir(i.posWS));
                float ndotv = saturate(abs(dot(normalize(i.normalWS), viewDir)));

                // Режим 6: вытянутый аэродинамический шлейф плазмы (для Stretch-частиц вихря и потока)
                if (_Mode > 5.5)
                {
                    half edgeFade = smoothstep(1.0, 0.70, r);
                    float streak = max(abs(p.x) * 0.56, abs(p.y) * 2.15);
                    half core = AaMask(streak, 0.24, px);
                    half halo = exp2(-5.4 * (p.x * p.x * 0.8 + p.y * p.y * 2.8)) * edgeFade;
                    half alpha = saturate((core * 0.92 + halo * 0.44) * vc.a) * visibility;
                    half3 light = (_OuterColor.rgb * halo * 0.90 + _BaseColor.rgb * core * 1.45) * vc.rgb * vc.a;
                    return half4(light * visibility, alpha);
                }

                // Режим 5: расширяющаяся волна-кольцо импульса (HorizontalBillboard)
                if (_Mode > 4.5)
                {
                    half edgeFade = smoothstep(1.0, 0.76, r);
                    float angle = atan2(p.y, p.x);
                    float wave = Fbm2(float2(cos(angle) * 2.6 + _Time.y * 1.4, sin(angle) * 2.6 + r * 4.0));
                    float ringRadius = 0.78 + (wave - 0.5) * 0.06;
                    float dRing = abs(r - ringRadius);
                    half core = AaMask(dRing, 0.024, px);
                    half glow = exp2(-12.0 * (dRing / 0.13) * (dRing / 0.13));
                    half innerAir = smoothstep(ringRadius, 0.36, r) * 0.07;
                    half alpha = saturate((core * 0.85 + glow * 0.42 + innerAir) * edgeFade * vc.a) * visibility;
                    half3 light = (_OuterColor.rgb * (glow * 0.85 + innerAir) + _BaseColor.rgb * core * 1.25)
                                * vc.rgb * edgeFade * vc.a;
                    return half4(light * visibility, alpha);
                }

                // Режим 4: антиалиасинговая искра / звезда-огонёк для Billboard-частиц
                if (_Mode > 3.5)
                {
                    half edgeFade = smoothstep(1.0, 0.72, r);
                    float2 ap = abs(p);
                    float crossArm = min(max(ap.x - 0.09, ap.y - 0.54), max(ap.y - 0.09, ap.x - 0.54));
                    half plus = smoothstep(px * 0.9, -px * 0.9, crossArm);
                    half diamond = AaMask(ap.x + ap.y, 0.34, px);
                    half core = max(plus * 0.90, diamond * 0.76);
                    half halo = exp2(-5.8 * r * r) * edgeFade;
                    half alpha = saturate((core * 0.92 + halo * 0.44) * vc.a) * visibility;
                    half3 light = (_OuterColor.rgb * halo * 0.90 + _BaseColor.rgb * core * 1.50) * vc.rgb * vc.a;
                    return half4(light * visibility, alpha);
                }

                // Режим 3: голографическое ядро маяка, орбитальные кольца и маркеры периметра
                if (_Mode > 2.5)
                {
                    half rim = pow(1.0 - ndotv, 1.80);
                    half core = pow(ndotv, 1.35);
                    float scan = 0.86 + 0.14 * sin(i.posWS.y * 26.0 - _Time.y * (4.5 + _Activation * 7.0));
                    half energy = saturate(rim * 1.25 + core * 0.62) * scan;
                    half boost = 1.05 + _Activation * 0.38 + _Flash * 1.25;
                    half alpha = saturate((rim * 0.84 + core * 0.52 + _Flash * 0.25) * vc.a) * visibility;
                    half3 light = lerp(_OuterColor.rgb, _BaseColor.rgb, saturate(core * 0.65 + rim * 0.55 + _Activation * 0.28))
                                * energy * boost * vc.rgb * vc.a;
                    return half4(light * visibility, alpha);
                }

                // Безшовная угловая координата по цилиндру (исключает стык на uv.x = 0/1)
                float theta = i.uv.x * 6.2831853;
                float2 cylRing = float2(cos(theta), sin(theta)) * _NoiseScale;

                // Режим 2: объёмный френелевский луч-маяк в небо (совместим с ExtractionZone и RaidCache)
                if (_Mode > 1.5)
                {
                    float v = saturate(i.uv.y);
                    half outerFresnel = pow(ndotv, 2.4);
                    half innerFresnel = pow(ndotv, 6.0);

                    float scroll = _Time.y * _ScrollSpeed * (1.0 + _Activation * 1.5 + _Flash * 0.8);
                    float n1 = Fbm2(cylRing + float2(0.0, v * 4.8 - scroll));
                    float n2 = Fbm2(cylRing * 1.92 + float2(3.7, v * 8.4 - scroll * 1.45));
                    half wisps = smoothstep(0.24, 0.86, n1 * 0.62 + n2 * 0.38);
                    half bands = 0.84 + 0.16 * sin(v * 20.0 - scroll * 2.8);

                    half bottomFade = smoothstep(0.0, 0.045, v);
                    half topFade = smoothstep(1.0, 0.14, v);
                    half anchorFlare = exp2(-36.0 * v * v) * 0.45;
                    half vEnv = bottomFade * topFade;

                    half shaft = outerFresnel * (0.36 + 0.54 * wisps) * bands;
                    half core = innerFresnel * (0.64 + 0.36 * n2);
                    half boost = (0.86 + _Activation * 0.32 + _Flash * 1.5) * vc.a;

                    half alpha = saturate((shaft * 0.46 + core * 0.58 + anchorFlare * outerFresnel) * vEnv * boost) * visibility;
                    half3 light = (_OuterColor.rgb * (shaft * 0.78 + anchorFlare * outerFresnel) + _BaseColor.rgb * (core * 1.18 + anchorFlare * innerFresnel))
                                * vEnv * boost * vc.rgb;
                    return half4(light * visibility, alpha);
                }

                // Режим 1: вертикальный голографический барьер периметра (читается поверх причалов, воды и неровного рельефа)
                if (_Mode > 0.5)
                {
                    float v = saturate(i.uv.y);
                    half fresnelRim = lerp(0.32, 0.92, pow(1.0 - ndotv, 1.55));
                    float scroll = _Time.y * _ScrollSpeed * (1.0 + _Activation * 1.7);

                    float ribs = 0.5 + 0.5 * cos(theta * 24.0 - scroll * 1.2);
                    float diag = frac(i.uv.x * 8.0 + v * 2.2 - scroll * 0.45);
                    half chevrons = smoothstep(0.15, 0.45, diag) * smoothstep(0.85, 0.55, diag);
                    float n = Fbm2(cylRing * 1.4 + float2(0.0, v * 3.5 - scroll * 0.9));

                    // Якорная полоса на уровне земли (y = 0 соответствует v = 0.32 на цилиндре -0.45..+1.00 м)
                    half groundLine = exp2(-200.0 * (v - 0.32) * (v - 0.32));
                    half vFade = smoothstep(0.0, 0.16, v) * smoothstep(1.0, 0.38, v);
                    half fillBand = smoothstep(0.12 + _Progress * 0.78, 0.04 + _Progress * 0.78, v) * _Activation * 0.22;

                    half pattern = (0.34 + 0.34 * ribs + 0.26 * chevrons) * (0.72 + 0.28 * n) + fillBand;
                    half intensity = (0.42 + _Activation * 0.38 + _Flash * 0.95);
                    half alpha = saturate((pattern * vFade * fresnelRim * 0.38 + groundLine * 0.52 * fresnelRim) * intensity * vc.a) * visibility;
                    half3 light = (_OuterColor.rgb * pattern * vFade * fresnelRim + _BaseColor.rgb * (groundLine * 0.78 + fillBand) * fresnelRim)
                                * intensity * vc.rgb * vc.a;
                    return half4(light * visibility, alpha);
                }

                // Режим 0: наземное тактическое кольцо периметра с живой дугой прогресса 0..360° и центральным маяком
                half quadFade = smoothstep(1.0, 0.975, r);
                float ringR = _RingRadiusRatio;
                float trackR = ringR * 0.875;
                float angle = atan2(p.x, p.y);
                float cw = frac(angle / 6.2831853);
                float spin = _Time.y * (0.28 + _Activation * 0.95);

                // Чёткий внешний контур зоны радиуса radius
                float dOuter = abs(r - ringR);
                float ticks = 0.66 + 0.34 * cos((angle - spin) * 32.0);
                float cardinals = pow(max(0.0, cos((angle - spin * 0.5) * 4.0)), 14.0);
                half outerCore = AaMask(dOuter, 0.0080, px) * (0.85 + 0.22 * ticks);
                half outerGlow = exp2(-22.0 * (dOuter / 0.048) * (dOuter / 0.048)) * (0.65 + 0.25 * ticks);

                // Внутренняя направляющая дорожка и 4 кардинальных отметки
                float dTrack = abs(r - trackR);
                half trackLine = AaMask(dTrack, 0.0040, px) * 0.38;
                half cardinalMark = AaMask(abs(r - (ringR - 0.042)), 0.010, px) * cardinals;

                // Мягкое радиальное свечение по внутренней кромке (середина чистая для читаемости досок/земли)
                half rimWash = smoothstep(ringR * 0.62, ringR, r) * smoothstep(ringR + 0.03, ringR - 0.01, r)
                             * (0.09 + _Activation * 0.10);

                // Живая 360° дуга прогресса удержания
                float arcBand = abs(r - lerp(trackR, ringR, 0.48));
                float arcWidth = (ringR - trackR) * 0.38;
                half inArcBand = AaMask(arcBand, arcWidth, px);
                float arcSoft = max(px * 1.4 / max(r, 0.25), 0.012);
                half arcFill = (_Progress >= 0.999) ? 1.0 : smoothstep(_Progress + arcSoft, _Progress - arcSoft, cw);
                half startCap = (_Progress >= 0.995) ? 1.0 : smoothstep(0.0, arcSoft * 0.65, cw);
                arcFill *= startCap * step(0.001, _Progress);
                float dTip = abs(cw - _Progress);
                dTip = min(dTip, 1.0 - dTip);
                half tipSpark = exp2(-1200.0 * dTip * dTip) * smoothstep(0.0, 0.03, _Progress) * smoothstep(1.0, 0.96, _Progress);
                half progressGlow = inArcBand * arcFill * (0.68 + 0.16 * _Activation) + tipSpark * smoothstep(0.14, 0.0, arcBand);

                // Центральный напольный излучатель (светится под парящим кристаллом)
                half centerCore = exp2(-38.0 * r * r) * (0.38 + 0.28 * _Activation + _Flash * 0.65);
                half centerRing = AaMask(abs(r - 0.14), 0.006, px) * (0.50 + 0.28 * _Activation);

                // Расширяющаяся волна сонара
                float pulseR = lerp(0.08, ringR, _Pulse);
                half pulseFade = smoothstep(0.0, 0.12, _Pulse) * smoothstep(1.0, 0.25, _Pulse);
                half pulseWave = (AaMask(abs(r - pulseR), 0.0075, px) * 0.65 + exp2(-24.0 * pow(abs(r - pulseR) / 0.05, 2.0)) * 0.40)
                               * pulseFade * (0.50 + _Activation * 0.45);

                half boost = 1.0 + _Activation * 0.20 + _Flash * 0.95;
                half coreSum = outerCore + cardinalMark * 0.80 + progressGlow + centerRing + pulseWave * 0.70;
                half glowSum = outerGlow + trackLine + rimWash + centerCore + pulseWave * 0.40;
                half alpha = saturate((coreSum * 0.82 + glowSum * 0.48) * quadFade * vc.a) * visibility;
                half3 light = (_OuterColor.rgb * glowSum + _BaseColor.rgb * coreSum * 1.15)
                            * boost * quadFade * vc.rgb * vc.a;
                return half4(light * visibility, alpha);
            }
            ENDHLSL
        }
    }
}
