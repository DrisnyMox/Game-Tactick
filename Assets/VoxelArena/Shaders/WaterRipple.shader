// Круги и пена на воде (WaterFx): плоские частицы поверх готовой воды. Сама вода при этом не дорожает.
// Цвет частицы — не цвет: r — сила волны, g — пена. uv.z — возраст 0..1, uv.w — случайное число частицы.
// Круг меняет наклон поверхности: гребень ловит небо и солнце, впадина темнее. На сушу круг не заходит: карта _WaterMap.
Shader "Game Tactick/Water Ripple"
{
    Properties
    {
        [NoScaleOffset] _DetailMap ("Пена (r), каустика (g), шум (b)", 2D) = "black" {}
        _Crests ("Гребней в круге", Range(1, 5)) = 1.7
        _Strength ("Сила гребней", Range(0, 3)) = 1
        _FoamStrength ("Плотность пены", Range(0, 1)) = 0.9
    }

    SubShader
    {
        // Сразу после воды: она рисуется в очереди Transparent
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+5" "IgnoreProjector" = "True" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fog
            #include "WaterFx.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float _Crests;
                half _Strength;
                half _FoamStrength;
            CBUFFER_END

            TEXTURECUBE(_WaterFxSky);  SAMPLER(sampler_WaterFxSky);
            TEXTURE2D(_WaterMap);      SAMPLER(sampler_WaterMap);
            float4 _WaterMapRect;

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float4 uv : TEXCOORD1;
                half3 kind : TEXCOORD2;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                // Чуть выше воды: на пологом взгляде точности глубины не хватает
                positionWS.y += WaterSway() + 0.012;
                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.uv = float4(input.uv.xy * 2.0 - 1.0, input.uv.zw);
                output.kind = input.color.rgb;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 p = input.positionWS.xz;
                float r = length(input.uv.xy);
                clip(1.0 - r);
                half wet = SAMPLE_TEXTURE2D_LOD(_WaterMap, sampler_WaterMap, (p - _WaterMapRect.xy) * _WaterMapRect.zw, 0).r;
                half onWater = smoothstep(0.008, 0.03, wet);
                float age = input.uv.z;
                half fade = (1.0 - age) * (1.0 - age * 0.5);
                float2 outward = input.uv.xy / max(r, 0.001);

                // Производные — до ветвлений: внутри них WebGL считать их не обязан
                float2 dx = ddx(p), dy = ddy(p);

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                half3 viewDirWS = normalize(GetCameraPositionWS() - input.positionWS);

                // Цуг волн у переднего края: снаружи резкий, внутрь затухает
                half envelope = smoothstep(1.0, 0.9, r) * smoothstep(0.92 - 0.62 * saturate(age + 0.35), 0.95, r);
                float phase = (r - 0.93) * _Crests * 13.0;
                half height = cos(phase) * envelope;
                half slope = -sin(phase) * envelope;
                half wave = input.kind.x * 2.0 * _Strength * fade * onWater;

                half3 normalWS = normalize(half3(outward.x * slope * wave * 0.6, 1.0, outward.y * slope * wave * 0.6));
                half3 reflected = reflect(-viewDirWS, normalWS);
                reflected.y = abs(reflected.y) + 0.02;
                half3 sky = SAMPLE_TEXTURECUBE_LOD(_WaterFxSky, sampler_WaterFxSky, reflected, 1.0).rgb;

                // Склон к солнцу и к небу за спиной волны светлее, обратный — темнее
                half lit = dot(half2(outward), normalize(mainLight.direction.xz + 0.001)) * slope;
                half seen = -dot(half2(outward), normalize(viewDirWS.xz + 0.001)) * slope;
                half shade = (lit * 0.75 + seen * 0.5 + height * 0.6) * wave;
                half grazing = 1.0 - saturate(viewDirWS.y);
                half3 sunny = mainLight.color * (saturate(mainLight.direction.y) * lerp(0.3, 1.0, mainLight.shadowAttenuation));
                half bright = saturate(shade);
                half dark = saturate(-shade);
                half3 color = (sky * (0.35 + 0.45 * grazing) + (_WaterFxBody.rgb + 0.25) * sunny * 0.45) * bright * 1.25;
                // Впадина гасит свет воды под собой, гребень немного закрывает её своим цветом
                half alpha = saturate(dark * 0.55 + bright * 0.5);

                // Пена: кружево стоит на воде, пятно расползается и рвётся от возраста
                UNITY_BRANCH
                if (input.kind.y > 0.01)
                {
                    float2 dp = p * 0.55 + input.uv.w * 7.0;
                    half lace = SAMPLE_TEXTURE2D_GRAD(_DetailMap, sampler_DetailMap, dp, dx * 0.55, dy * 0.55).r;
                    half noise = SAMPLE_TEXTURE2D_GRAD(_DetailMap, sampler_DetailMap, p * 0.19 + input.uv.w * 3.0, dx * 0.19, dy * 0.19).b;
                    half patch = saturate(1.15 - r * 1.25 + (noise - 0.5) * 0.9);
                    half amount = patch * input.kind.y * lerp(1.3, 0.0, age * age * 0.4 + age * 0.6);
                    half foam = smoothstep(0.92 - amount, 1.22 - amount, lace) * saturate(amount * 2.5) * _FoamStrength * onWater;
                    // Кромка пятна не обрывается по кругу
                    foam *= smoothstep(1.0, 0.75, r);
                    half3 foamColor = FoamLight(mainLight);
                    // Тёплое солнце на тёмной воде делает пятно бежевым: у шага оно той же яркости, но белое
                    foamColor = lerp(foamColor, dot(foamColor, half3(0.3, 0.59, 0.11)) * half3(0.97, 1.01, 1.05), input.kind.z * 0.8);
                    color = lerp(color, foamColor, foam);
                    alpha = lerp(alpha, 1.0, foam);
                }
                return WithFog(color, alpha, input.positionWS);
            }
            ENDHLSL
        }
    }
}
