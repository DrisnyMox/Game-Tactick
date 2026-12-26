// Корона всплеска (WaterFx): стенка воды по кругу, которая встаёт с поверхности, рвётся по верху и опадает.
// Узкая и высокая — фонтан от пули и столб взрыва. Частица рисует сетку цилиндра, но место каждой вершины считает
// шейдер: uv.x — оборот, uv.y — высота, размер частицы — радиус, высота и развал стенки наружу.
Shader "Game Tactick/Water Crown"
{
    Properties
    {
        [NoScaleOffset] _DetailMap ("Пена (r), каустика (g), шум (b)", 2D) = "black" {}
        _Opacity ("Плотность", Range(0, 1)) = 0.92
        _Ragged ("Рваность верха", Range(0, 1)) = 0.75
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+8" "IgnoreProjector" = "True" }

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
                half _Opacity;
                half _Ragged;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                half4 color : COLOR;
                float4 uv : TEXCOORD0;
                // xyz — место частицы, w — радиус
                float4 center : TEXCOORD1;
                // x — высота, y — развал
                float4 size : TEXCOORD2;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float4 uv : TEXCOORD1;
                // w — доля пены: 1 — белая вода
                half4 outward : TEXCOORD2;
                // Сколько повторов рисунка по кругу: у широкой короны больше, чтобы клочья были одного размера
                nointerpolation float2 tiles : TEXCOORD3;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                float age = input.uv.z;
                float turn = input.uv.x * 6.2831853 + input.uv.w * 6.0;
                float up = input.uv.y;
                float2 dir = float2(cos(turn), sin(turn));
                float radius = input.center.w;
                // Быстро встаёт, медленно опадает
                float rise = sin(3.14159 * pow(saturate(age), 0.62));
                float height = input.size.x * rise;
                // Неровный край живёт в форме, а не только в прозрачности
                float wobble = sin(turn * 5.0 + input.uv.w * 40.0) * 0.08 + sin(turn * 9.0 + input.uv.w * 90.0) * 0.07;
                float r = radius * (0.55 + 0.75 * sqrt(age)) + height * input.size.y * up * up * (1.0 + wobble);
                float3 positionWS = input.center.xyz;
                positionWS.xz += dir * r * (1.0 + wobble * 0.6);
                positionWS.y += WaterSway() + height * up * (1.0 + wobble * 1.2) - 0.02;
                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.uv = input.uv;
                output.outward = half4(normalize(half3(dir.x, 0.35, dir.y)), input.color.r);
                output.tiles = float2(max(1.0, round(r * 2.2)), max(input.size.x, 0.2));
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float turn = input.uv.x;
                float up = input.uv.y;
                float age = input.uv.z;
                float seed = input.uv.w * 13.0;
                // Рисунок бежит вверх вместе со струями и замедляется
                float flow = up * input.tiles.y * 0.42 - sqrt(age) * input.tiles.y * 0.35;
                half teeth = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, float2(turn * input.tiles.x, seed)).b;
                half lace = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, float2(turn * input.tiles.x * 2.0, flow + seed)).r;
                half noise = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, float2(turn * input.tiles.x, flow * 0.6 + seed * 1.3)).b;

                // Верх рвётся зубцами, стенка — дырами, чем старше, тем сильнее
                half top = 1.0 - _Ragged * saturate(1.35 * teeth - 0.1);
                half body = (top - up) * 2.2 + 0.25 + (lace - 0.45) * 0.55 + (noise - 0.5) * 1.1;
                half cut = lerp(0.12, 1.45, age * age);
                half mask = smoothstep(cut, cut + 0.22, body);
                half thick = saturate((body - cut) * 0.9);
                mask *= saturate((1.0 - age) * 5.0) * smoothstep(0.0, 0.06, up + 0.03);
                half alpha = mask * _Opacity * lerp(0.62, 1.0, max(thick, smoothstep(top - 0.35, top, up)));
                clip(alpha - 0.004);

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                if (input.outward.w < 0.99)
                {
                    half crest = max(1.0 - smoothstep(0.05, 0.4, body - cut), smoothstep(top - 0.4, top, up));
                    half4 clear = WaterAndFoam(mask * _Opacity * saturate((1.0 - age) * 1.8), crest, 0.55, input.outward.w, mainLight);
                    return WithFog(clear.rgb, clear.a, input.positionWS);
                }
                half3 white = FoamLight(mainLight);
                // Округлость: солнечная сторона светлее, комки шума дают объём
                half round = 0.72 + 0.34 * saturate(dot(input.outward.xyz, mainLight.direction)) + (noise - 0.5) * 0.4;
                half3 color = lerp(_WaterFxBody.rgb * white * 1.25 + white * 0.18, white * round, saturate(0.12 + thick * 0.75 + lace * 0.35));
                half3 viewDirWS = normalize(GetCameraPositionWS() - input.positionWS);
                color += mainLight.color * (pow(saturate(dot(-viewDirWS, mainLight.direction)), 4.0) * 0.3 * mainLight.shadowAttenuation);
                return WithFog(color * alpha, alpha, input.positionWS);
            }
            ENDHLSL
        }
    }
}
