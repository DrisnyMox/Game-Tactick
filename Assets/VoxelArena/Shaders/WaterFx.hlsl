// Общее для брызг и кругов: цвет воды этой карты и свет. Значения ставит WaterFx при генерации
#ifndef WATER_FX_INCLUDED
#define WATER_FX_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

half4 _WaterFxBody;
half4 _WaterFxFoam;
// Цвет брызг: оттенок воды этой карты, но светлее, чтобы они читались и на воде, и на одежде
half4 _WaterFxClear;
// x — уровень ниже верха вокселя, y — качание, z — высота моря
float4 _WaterFxLevel;

TEXTURE2D(_DetailMap);  SAMPLER(sampler_DetailMap);

// Тот же ход уровня, что у вершин воды (VoxelWater)
float WaterSway() { return _WaterFxLevel.y * sin(_Time.y * 0.9) - _WaterFxLevel.x; }

// Белая вода: освещена как пена в VoxelWater
half3 FoamLight(Light light)
{
    half sunUp = saturate(light.direction.y);
    return _WaterFxFoam.rgb * (light.color * (sunUp * lerp(0.35, 1.0, light.shadowAttenuation)) + SampleSH(half3(0, 1, 0)) * 0.6);
}

// Брызги воды с пеной. shape — силуэт, crest — гребень: край струи или светлая середина капли, foam — доля пены:
// 0 — чистая вода, ближе к 1 гребни белее. Возвращает цвет, уже умноженный на плотность
half4 WaterAndFoam(half shape, half crest, half density, half foam, Light light)
{
    half3 daylight = light.color * (saturate(light.direction.y) * lerp(0.35, 1.0, light.shadowAttenuation)) + SampleSH(half3(0, 1, 0)) * 0.6;
    half white = saturate(foam * (0.25 + crest * 1.6));
    half alpha = shape * saturate(density + crest * 0.2 + white * 0.4);
    half3 color = lerp(lerp(_WaterFxClear.rgb, half3(1, 1, 1), crest * 0.3), lerp(_WaterFxFoam.rgb, half3(0.94, 1.0, 1.06), 0.6), white);
    return half4(color * daylight * alpha, alpha);
}

half4 WithFog(half3 color, half alpha, float3 positionWS)
{
    float fogFactor = ComputeFogFactorZ0ToFar(max(-TransformWorldToView(positionWS).z - _ProjectionParams.y, 0));
    return half4(MixFogColor(color, unity_FogColor.rgb * alpha, fogFactor), alpha);
}
#endif
