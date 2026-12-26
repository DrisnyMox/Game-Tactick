// Брызги (WaterFx): струи, капли и водяная пыль. Форму рисует шейдер по шуму из текстуры пены воды,
// своих картинок нет. uv.z — возраст 0..1, uv.w — случайное число частицы. Струя и капля вытянуты по скорости: uv.x вдоль неё.
Shader "Game Tactick/Water Spray"
{
    Properties
    {
        [NoScaleOffset] _DetailMap ("Пена (r), каустика (g), шум (b)", 2D) = "black" {}
        [Enum(Drop, 0, Sheet, 1, Mist, 2)] _Kind ("Вид", Float) = 1
        _Opacity ("Плотность", Range(0, 1)) = 0.9
        _BodyTint ("Доля цвета воды в тонких местах", Range(0, 1)) = 0.45
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+10" "IgnoreProjector" = "True" }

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
                float _Kind;
                half _Opacity;
                half _BodyTint;
            CBUFFER_END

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
                // x — плотность, y — доля пены: 1 — белая вода
                half2 look : TEXCOORD2;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.uv = input.uv;
                output.look = half2(input.color.a, input.color.r);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                // Вода уже нарисована и глубины не пишет: часть брызг под поверхностью срезается здесь
                half above = saturate((input.positionWS.y - _WaterFxLevel.z - WaterSway()) * 14.0);
                float2 q = input.uv.xy * 2.0 - 1.0;
                float age = input.uv.z;
                float seed = input.uv.w * 17.0;
                half mask;
                half thick;
                half crest = 0;

                if (_Kind < 0.5)
                {
                    // Капля: плотная, со светлой серединой
                    half d = dot(q, q);
                    mask = smoothstep(1.0, 0.55, d);
                    thick = smoothstep(0.9, 0.0, d);
                    mask *= saturate((1.0 - age) * 6.0);
                    crest = smoothstep(0.6, 0.0, d);
                }
                else if (_Kind < 1.5)
                {
                    // Струя: у основания уже, к голове шире и рваная. Со временем рвётся на клочья
                    half along = input.uv.x;
                    half noise = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, float2(along * 0.42 - age * 0.12, q.y * 0.13) + seed).b;
                    half lace = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, float2(along * 1.1 - age * 0.25, q.y * 0.3) + seed * 1.7).r;
                    half width = lerp(0.45, 0.95, smoothstep(0.0, 0.75, along));
                    half across = 1.0 - abs(q.y) / width;
                    half ends = smoothstep(0.0, 0.25, along) * smoothstep(1.0, 0.7, along);
                    half body = across * 0.9 * ends + (noise - 0.5) * 1.5 * ends + (lace - 0.4) * 0.85 * ends;
                    half cut = lerp(0.1, 0.78, age * age * 0.6 + age * 0.4);
                    mask = smoothstep(cut, cut + 0.2, body) * saturate((1.0 - age) * 4.0);
                    thick = saturate((body - cut) * 1.6);
                    // Плёнка воды: по краю собирается в валик
                    crest = 1.0 - smoothstep(0.04, 0.3, body - cut);
                }
                else
                {
                    // Пыль: мягкое облачко
                    half noise = SAMPLE_TEXTURE2D(_DetailMap, sampler_DetailMap, input.uv.xy * 0.28 + seed + age * 0.05).b;
                    mask = smoothstep(1.0, 0.1, length(q) + (noise - 0.5) * 0.9) * sin(saturate(age * 1.05 + 0.08) * 3.0);
                    thick = 1.0;
                }

                half alpha = saturate(mask * input.look.x * _Opacity) * above;
                // У самой камеры капля выглядела бы белым овалом в пол-экрана
                alpha *= saturate((distance(GetCameraPositionWS(), input.positionWS) - 1.0) * 0.6);
                clip(alpha - 0.004);
                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                if (input.look.y < 0.99)
                {
                    // Струя в полёте тает целиком: иначе от неё оставался пустой белый контур
                    if (_Kind > 0.5)
                    {
                        half fresh = saturate((1.0 - age) * 1.35);
                        alpha *= fresh * fresh;
                        crest *= fresh;
                    }
                    half4 clear = WaterAndFoam(alpha, crest, _Kind < 0.5 ? 0.8 : 0.6, input.look.y, mainLight);
                    return WithFog(clear.rgb, clear.a, input.positionWS);
                }
                half3 white = FoamLight(mainLight);
                // Против солнца тонкая струя светится насквозь
                half3 viewDirWS = normalize(GetCameraPositionWS() - input.positionWS);
                half through = pow(saturate(dot(-viewDirWS, mainLight.direction)), 4.0) * mainLight.shadowAttenuation;
                half3 color = white * lerp(lerp(half3(1, 1, 1), _WaterFxBody.rgb + 0.3, _BodyTint), half3(1, 1, 1), thick);
                // Верх струи на свету, низ в своей тени
                color *= 0.8 + 0.25 * saturate(q.y * 0.5 + 0.5);
                color += mainLight.color * through * 0.35;
                return WithFog(color * alpha, alpha, input.positionWS);
            }
            ENDHLSL
        }
    }
}
