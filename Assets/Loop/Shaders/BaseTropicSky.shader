Shader "AquaWastes/TropicSkybox"
{
    Properties
    {
        _ZenithColor ("Zenith Color", Color) = (0.04, 0.24, 0.72, 1)
        _MidSkyColor ("Mid Sky Color", Color) = (0.14, 0.50, 0.88, 1)
        _HorizonColor ("Horizon Color", Color) = (0.58, 0.87, 0.96, 1)
        [HDR] _SunColor ("Sun Glow Color", Color) = (1.6, 1.42, 1.08, 1)
        [HDR] _CloudLitColor ("Cloud Sunlit Color", Color) = (1.42, 1.40, 1.35, 1)
        _CloudShadowColor ("Cloud Shadow Color", Color) = (0.48, 0.68, 0.88, 1)
        _Exposure ("Exposure", Range(0.2, 3.0)) = 1.15
        _CloudCoverage ("Cloud Coverage", Range(-0.5, 0.5)) = 0.08
    }

    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" "RenderPipeline"="UniversalPipeline" }
        Cull Off
        ZWrite Off

        Pass
        {
            Name "Sky"
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor;
                half4 _MidSkyColor;
                half4 _HorizonColor;
                half4 _SunColor;
                half4 _CloudLitColor;
                half4 _CloudShadowColor;
                float _Exposure;
                float _CloudCoverage;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dirWS : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.dirWS = input.positionOS.xyz;
                return output;
            }

            float Hash31(float3 p)
            {
                p = frac(p * 0.1031);
                p += dot(p, p.yzx + 33.33);
                return frac((p.x + p.y) * p.z);
            }

            float Noise3(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);

                float n000 = Hash31(i + float3(0, 0, 0));
                float n100 = Hash31(i + float3(1, 0, 0));
                float n010 = Hash31(i + float3(0, 1, 0));
                float n110 = Hash31(i + float3(1, 1, 0));
                float n001 = Hash31(i + float3(0, 0, 1));
                float n101 = Hash31(i + float3(1, 0, 1));
                float n011 = Hash31(i + float3(0, 1, 1));
                float n111 = Hash31(i + float3(1, 1, 1));

                float nx00 = lerp(n000, n100, f.x);
                float nx10 = lerp(n010, n110, f.x);
                float nx01 = lerp(n001, n101, f.x);
                float nx11 = lerp(n011, n111, f.x);
                float nxy0 = lerp(nx00, nx10, f.y);
                float nxy1 = lerp(nx01, nx11, f.y);
                return lerp(nxy0, nxy1, f.z);
            }

            float Fbm3(float3 p)
            {
                float sum = 0.0;
                float amp = 0.5;
                sum += Noise3(p) * amp; p = p * 2.03 + float3(17.1, 31.7, 11.3); amp *= 0.5;
                sum += Noise3(p) * amp; p = p * 2.05 + float3(23.4, 13.9, 29.1); amp *= 0.5;
                sum += Noise3(p) * amp; p = p * 2.02 + float3(41.2, 19.3, 37.8); amp *= 0.5;
                sum += Noise3(p) * amp; p = p * 2.04 + float3(7.5, 53.1, 15.7); amp *= 0.5;
                sum += Noise3(p) * amp;
                return sum;
            }

            float CloudDensity(float3 dir, out float heightNorm)
            {
                float elev = dir.y;
                heightNorm = saturate((elev - 0.03) / 0.36);
                if (elev <= 0.015 || elev >= 0.62)
                    return 0.0;

                float3 bankCoord = float3(dir.x, elev * 1.15, dir.z) * 2.6 + float3(1.8, 0.4, -2.2);
                float macro = Fbm3(bankCoord);

                float3 lobeCoord = float3(dir.x, elev * 1.85, dir.z) * 7.2 + float3(macro * 0.45, 0.0, -macro * 0.35);
                float billows = Fbm3(lobeCoord);
                float detail = Noise3(lobeCoord * 2.4 + float3(4.1, 8.7, 2.3));

                // Плотная гряда кучевых башен у горизонта с чистым плоским основанием и рваными верхушками
                float baseMask = smoothstep(0.022, 0.072, elev);
                float maxHeight = lerp(0.12, 0.44, saturate((macro - 0.32) * 2.3));
                float topFade = 1.0 - smoothstep(maxHeight * 0.50, maxHeight, elev);

                float body = macro * 0.54 + billows * 0.38 + detail * 0.16 + _CloudCoverage;
                float density = saturate((body - 0.55) * 9.0) * baseMask * topFade;
                return density;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 dir = normalize(input.dirWS);
                float elev = saturate(dir.y);

                // Насыщенный летний тропический градиент от бирюзово-светлого горизонта к яркой синеве
                float skyCurve = 1.0 - pow(1.0 - elev, 4.0);
                half3 lowerSky = lerp(_HorizonColor.rgb, _MidSkyColor.rgb, smoothstep(0.0, 0.24, skyCurve));
                half3 skyCol = lerp(lowerSky, _ZenithColor.rgb, pow(saturate(elev), 0.72));

                // Отражённый свет неба ниже горизонта, чтобы водная рябь и cubemap сверкали
                if (dir.y < 0.0)
                {
                    half3 seaReflect = lerp(_HorizonColor.rgb, _MidSkyColor.rgb * 0.82, saturate(-dir.y * 2.2));
                    return half4(seaReflect * _Exposure, 1.0);
                }

                // Солнечный ореол, согласованный с DirectionalLight
                float3 sunDir = normalize(_MainLightPosition.xyz);
                float sunDot = saturate(dot(dir, sunDir));
                float wideHalo = pow(sunDot, 10.0) * 0.16;
                float tightHalo = pow(sunDot, 96.0) * 0.45;
                float sunDisc = smoothstep(0.9988, 0.9997, sunDot) * 2.0;
                skyCol += _SunColor.rgb * (wideHalo + tightHalo + sunDisc);

                // Скульптурные кучевые облака с направленной светотенью по направлению к Солнцу
                float hNorm = 0.0;
                float density = CloudDensity(dir, hNorm);
                if (density > 0.001)
                {
                    float sunDummy = 0.0;
                    float sunSample = CloudDensity(normalize(dir + sunDir * 0.032), sunDummy);
                    float directionalLit = saturate(0.42 + (density - sunSample) * 3.4 + hNorm * 0.78);
                    half3 cloudBase = lerp(_CloudShadowColor.rgb, _CloudLitColor.rgb, directionalLit);
                    half3 silverLining = _SunColor.rgb * pow(sunDot, 7.0) * (1.0 - density * 0.55) * 0.38;
                    half3 cloudCol = cloudBase + silverLining;

                    // Мягкое растворение нижних/дальних облаков в воздушной дымке горизонта
                    float horizonBlend = smoothstep(0.02, 0.13, elev);
                    skyCol = lerp(skyCol, cloudCol, density * horizonBlend);
                }

                // Тонкая утренняя морская дымка только у самой линии воды
                float horizonHaze = pow(1.0 - elev, 18.0) * 0.55;
                skyCol = lerp(skyCol, _HorizonColor.rgb, horizonHaze);

                return half4(skyCol * _Exposure, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
