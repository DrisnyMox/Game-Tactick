// Процедурные эффекты гранаты и взрыва (вспышка ядра, объёмный огненный шар с переходом в копоть,
// ударная волна, рикошетящие искры, шлейф броска, клубящийся дым/пыль и дуга прицела) для URP и WebGL.
Shader "Game Tactick/Grenade VFX"
{
    Properties
    {
        [MainColor][HDR] _BaseColor ("Core / HDR tint", Color) = (4.2, 2.5, 0.85, 1)
        _OuterColor ("Outer / Smoke tint", Color) = (0.34, 0.30, 0.27, 1)
        _Mode ("Mode (0=Flash,1=Fireball,2=Wave,3=Spark,4=Trail,5=Smoke,6=Arc,7=Ring,8=Beacon)", Float) = 0
        _Softness ("Edge softness", Range(0.05, 1.5)) = 0.55
        _NoiseScale ("Noise scale", Float) = 2.8
        _ScrollSpeed ("Scroll speed", Float) = 1.6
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
                float3 normalOS : NORMAL;
                float4 uv : TEXCOORD0;
                half4 color : COLOR;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 clip : SV_POSITION;
                float4 uv : TEXCOORD0;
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

            float Fbm3(float2 p)
            {
                float v = 0.56 * ValueNoise(p);
                v += 0.29 * ValueNoise(p * 2.13 + 5.7);
                v += 0.15 * ValueNoise(p * 4.41 + 11.3);
                return v;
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

                // Режим 8: объёмный сферический огонёк запала без плоских граней с любой камеры
                if (_Mode > 7.5)
                {
                    float3 viewDir = normalize(GetWorldSpaceViewDir(i.posWS));
                    float ndotv = saturate(abs(dot(normalize(i.normalWS), viewDir)));
                    half core = pow(ndotv, 5.5);
                    half halo = pow(ndotv, 3.0) * 0.65;
                    half alpha = saturate((core + halo) * vc.a) * visibility;
                    half3 light = (_OuterColor.rgb * halo + _BaseColor.rgb * core) * vc.rgb * vc.a;
                    return half4(light * visibility, alpha);
                }

                float2 p = i.uv.xy * 2.0 - 1.0;
                float r = length(p);
                float px = max(length(float2(ddx(p.x), ddy(p.y))), 0.003);
                float age = saturate(i.uv.z);
                float seed = i.uv.w * 19.37;

                // Режим 4: тонкий аэродинамический дымный шлейф броска (TrailRenderer, uv.x: 0 хвост -> 1 граната)
                if (_Mode > 3.5 && _Mode < 4.5)
                {
                    float along = saturate(i.uv.x);
                    float n = Fbm3(float2(along * 9.0 - _Time.y * _ScrollSpeed * 2.5, p.y * 2.2));
                    float across = abs(p.y + (n - 0.5) * 0.34 * (1.0 - along));
                    float halfW = lerp(0.86, 0.28, along);
                    half wisp = smoothstep(0.18, 0.82, n + 0.26 * along);
                    half body = exp2(-3.2 * (across / max(halfW, 0.05)) * (across / max(halfW, 0.05)))
                              * smoothstep(1.0, 0.78, abs(p.y)) * wisp;
                    half core = AaMask(abs(p.y), lerp(0.06, 0.20, along * along), px) * smoothstep(0.55, 0.98, along);
                    half taper = smoothstep(0.0, 0.14, along) * smoothstep(1.0, 0.88, along);
                    half alpha = saturate((body * 0.55 + core * 0.45) * taper * vc.a) * visibility;
                    half3 light = (_OuterColor.rgb * body * 0.75 + _BaseColor.rgb * core * 1.1) * vc.rgb * taper * vc.a;
                    return half4(light * visibility, alpha);
                }

                // Режим 6: пунктирная баллистическая траектория броска при удержании G (LineRenderer)
                if (_Mode > 5.5 && _Mode < 6.5)
                {
                    float along = saturate(i.uv.x);
                    float across = abs(p.y);
                    float dashPhase = frac(along * _NoiseScale - _Time.y * _ScrollSpeed);
                    half dash = smoothstep(0.05, 0.16, dashPhase) * smoothstep(0.76, 0.58, dashPhase);
                    half core = AaMask(across, 0.28, px);
                    half glow = exp2(-4.5 * across * across) * smoothstep(1.0, 0.75, across);
                    half ends = smoothstep(0.0, 0.07, along) * smoothstep(1.0, 0.94, along);
                    half mask = (dash * 0.88 + 0.16) * ends * vc.a;
                    half alpha = saturate((core * 0.75 + glow * 0.42) * mask) * visibility;
                    half3 tint = lerp(_OuterColor.rgb, _BaseColor.rgb, saturate(core * 0.85 + along * 0.25));
                    half3 light = tint * (core * 1.35 + glow * 0.75) * vc.rgb * mask;
                    return half4(light * visibility, alpha);
                }

                half edgeFade = smoothstep(1.0, 0.72, r);

                // Режим 7: деликатный тактический индикатор радиуса поражения (Quad)
                if (_Mode > 6.5)
                {
                    float angle = atan2(p.y, p.x);
                    float ticks = 0.58 + 0.42 * cos(angle * 28.0 + _Time.y * 1.4);
                    float dOuter = abs(r - 0.90);
                    float dInner = abs(r - 0.11);
                    half outerRing = AaMask(dOuter, 0.009, px) * ticks;
                    half outerGlow = exp2(-18.0 * (dOuter / 0.10) * (dOuter / 0.10)) * ticks;
                    half centerDot = AaMask(r, 0.030, px) + AaMask(dInner, 0.009, px) * 0.55;
                    half rimGrad = smoothstep(0.55, 0.90, r) * smoothstep(0.96, 0.90, r) * 0.06;
                    half alpha = saturate((outerRing * 0.78 + outerGlow * 0.24 + centerDot * 0.85 + rimGrad) * edgeFade * vc.a) * visibility;
                    half3 light = (_OuterColor.rgb * (outerGlow * 0.65 + rimGrad) + _BaseColor.rgb * (outerRing * 0.95 + centerDot * 1.05))
                                * vc.rgb * edgeFade * vc.a;
                    return half4(light * visibility, alpha);
                }

                // Режим 2: тонкая сверхзвуковая ударная волна-кольцо
                if (_Mode > 1.5 && _Mode < 2.5)
                {
                    float angle = atan2(p.y, p.x);
                    float wave = Fbm3(float2(angle * 3.0 + seed, r * 5.0 - age * 3.2));
                    float ringRadius = 0.80 + (wave - 0.5) * 0.05;
                    float dRing = abs(r - ringRadius);
                    half ringCore = AaMask(dRing, 0.015, px);
                    half ringGlow = exp2(-14.0 * (dRing / 0.14) * (dRing / 0.14));
                    half innerAir = smoothstep(ringRadius, 0.45, r) * 0.06 * (1.0 - age);
                    half alpha = saturate((ringCore * 0.70 + ringGlow * 0.34 + innerAir) * edgeFade * vc.a) * visibility;
                    half3 light = (_OuterColor.rgb * (ringGlow * 0.70 + innerAir) + _BaseColor.rgb * ringCore * 1.15)
                                * vc.rgb * edgeFade * vc.a;
                    return half4(light * visibility, alpha);
                }

                // Режим 3: яркая вытянутая искра осколка / запала / блик чеки
                if (_Mode > 2.5 && _Mode < 3.5)
                {
                    float streak = max(abs(p.x) * 0.65, abs(p.y) * 2.1);
                    half core = AaMask(streak, 0.24, px);
                    half halo = exp2(-5.2 * r * r) * edgeFade;
                    half alpha = saturate((core * 0.95 + halo * 0.50) * vc.a) * visibility;
                    half3 light = (_OuterColor.rgb * halo * 1.15 + _BaseColor.rgb * core * 1.75) * vc.rgb * vc.a;
                    return half4(light * visibility, alpha);
                }

                // Режим 0: мгновенная плазменная вспышка ядра с радиальными языками
                if (_Mode < 0.5)
                {
                    float angle = atan2(p.y, p.x);
                    float spikes = Fbm3(float2(angle * 3.8 + seed, r * 2.4 - _Time.y * 4.0));
                    float rad = r / max(0.75 + 0.35 * spikes, 0.2);
                    half core = exp2(-7.5 * rad * rad);
                    half halo = exp2(-2.9 * r * r) * (0.65 + 0.35 * spikes);
                    half mask = saturate((core * 1.15 + halo * 0.65) * edgeFade * vc.a);
                    half3 tint = lerp(_OuterColor.rgb, _BaseColor.rgb, saturate(core * 1.35 + 0.15));
                    return half4(tint * mask * vc.rgb * visibility, mask * visibility);
                }

                // Режим 5: объёмный двухтоновый клубящийся дым / песчаная пыль с domain-warping
                if (_Mode > 4.5 && _Mode < 5.5)
                {
                    float2 sq = float2(
                        Fbm3(p * _NoiseScale + float2(seed * 0.23, -age * _ScrollSpeed * 0.6)),
                        Fbm3(p * _NoiseScale + float2(seed * 0.47 + 3.1, -age * _ScrollSpeed * 0.8 + 2.4))
                    );
                    float2 nuv = p * _NoiseScale + (sq - 0.5) * 0.95 + float2(seed * 0.19, -age * _ScrollSpeed * 0.70);
                    float n1 = Fbm3(nuv);
                    float n2 = Fbm3(nuv * 2.05 + 4.3);
                    float shape = (1.0 - r * 0.94) + (n1 * 0.62 + n2 * 0.38 - 0.46) * 0.88;
                    float erode = lerp(0.12, 0.58, pow(age, 1.5));
                    half density = smoothstep(erode, erode + max(_Softness, 0.16), shape) * smoothstep(1.0, 0.64, r);
                    // Солнечный свет сверху и густая тёмная тень в складках снизу
                    half topShade = saturate(0.42 + p.y * 0.42 + (n2 - 0.5) * 0.42);
                    half3 shaded = lerp(_OuterColor.rgb * 0.42, _BaseColor.rgb, topShade);
                    half alpha = saturate(density * vc.a * 0.90) * visibility;
                    return half4(shaded * vc.rgb * alpha, alpha);
                }

                // Режим 1: объёмный турбулентный огненный шар с domain-warping, раскалённым ядром и густой сажей
                float2 q = float2(
                    Fbm3(p * _NoiseScale + float2(seed * 0.31, -age * _ScrollSpeed * 0.85)),
                    Fbm3(p * _NoiseScale + float2(seed * 0.53 + 4.2, -age * _ScrollSpeed * 1.1 + 1.7))
                );
                float2 fuv = p * _NoiseScale + (q - 0.5) * 1.25 + float2(0.0, -age * _ScrollSpeed * 0.45);
                float fn1 = Fbm3(fuv);
                float fn2 = Fbm3(fuv * 2.25 + float2(2.7, -age * 1.6));
                float turb = fn1 * 0.60 + fn2 * 0.40;

                float ball = (1.0 - r * 0.92) + (turb - 0.42) * 0.92;
                float fireErode = lerp(0.08, 0.64, pow(age, 1.35));
                half cloudMask = smoothstep(fireErode, fireErode + max(_Softness, 0.14), ball) * smoothstep(1.0, 0.62, r);

                float centerBias = saturate(1.0 - r * 1.15);
                float heat = saturate((1.0 - age * 1.38) * 0.92 + centerBias * 0.45 + (turb - 0.46) * 0.72);
                half shade = saturate(0.45 + p.y * 0.35 + fn2 * 0.35);
                half3 sootColor = _OuterColor.rgb * lerp(0.32, 0.95, shade);
                half3 redCoal = half3(1.15, 0.16, 0.02);
                half3 orangeFire = half3(2.90, 0.72, 0.08);
                half3 hotCore = _BaseColor.rgb;

                half3 flameColor = sootColor;
                flameColor = lerp(flameColor, redCoal, smoothstep(0.18, 0.36, heat));
                flameColor = lerp(flameColor, orangeFire, smoothstep(0.34, 0.64, heat));
                flameColor = lerp(flameColor, hotCore, smoothstep(0.62, 0.90, heat));

                half fireRatio = smoothstep(0.22, 0.56, heat);
                half smokeAlpha = cloudMask * vc.a * lerp(0.92, 0.78, fireRatio);
                half3 light = flameColor * cloudMask * vc.rgb * vc.a * lerp(0.85, 1.45, fireRatio);
                return half4(light * visibility, smokeAlpha * visibility);
            }
            ENDHLSL
        }
    }
}
