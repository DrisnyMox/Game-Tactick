// Входные данные шейдера Worn Surface. Места износа берутся из маски по мировым координатам, а не из плитки,
// поэтому на соседних повторах плитки пятна разные.
#ifndef GAME_TACTICK_WORN_SURFACE_INPUT_INCLUDED
#define GAME_TACTICK_WORN_SURFACE_INPUT_INCLUDED

// Проходы Lit подключают LitInput.hlsl со своим блоком констант. Он закрыт: свойства износа должны лежать
// в UnityPerMaterial, иначе материал выпадает из SRP Batcher.
#define UNIVERSAL_LIT_INPUT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/CommonMaterial.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
#if UNITY_VERSION >= 60070000
// В URP 17.7+ SurfaceInput.hlsl устарел: текстуры материала и геттеры для Shaders/Utils/*.hlsl объявляются здесь.
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceData.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/DebugMipmapStreamingMacros.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/NormalMap.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/DetailMap.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ParallaxMap.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/MetallicSpecGloss.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/AlphaBlend.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/OcclusionMap.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/ClearCoat.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/Emission.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/ParallaxMapping.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/SurfaceType.hlsl"
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Macros.hlsl"
#else
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SurfaceInput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DBuffer.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/Utils/SurfaceType.hlsl"
#endif

CBUFFER_START(UnityPerMaterial)
    float4 _BaseMap_ST;
    float4 _BaseMap_TexelSize;
    half4 _BaseColor;
    half4 _FadeColor;
    half4 _StainColor;
    float _WearTiling;
    float _MaskSize;
    half _BumpScale;
    half _Smoothness;
    half _Metallic;
    half _Cutoff;
    half _FadeStrength;
    half _WearAmount;
    half _WearEdges;
    half _WearVariation;
    half _WearBreakup;
    half _WearSoftness;
    half _WearBumpScale;
    half _WearSmoothness;
    half _StainStrength;
    UNITY_TEXTURE_STREAMING_DEBUG_VARS;
CBUFFER_END

#if UNITY_VERSION >= 60070000
TEXTURE2D(_BaseMap);        SAMPLER(sampler_BaseMap);
TEXTURE2D(_BumpMap);        SAMPLER(sampler_BumpMap);
UNITY_TEXTURE_STREAMING_DEBUG_VARS_FOR_TEX(_BaseMap);
#endif
TEXTURE2D(_WearMap);        SAMPLER(sampler_WearMap);
TEXTURE2D(_WearBumpMap);
TEXTURE2D(_WearMask);       SAMPLER(sampler_WearMask);

#if UNITY_VERSION >= 60070000
half4 GetBaseColor()            { return _BaseColor; }
half4 GetSpecColor()            { return half4(0.0h, 0.0h, 0.0h, 0.0h); }
half4 GetEmissionColor()        { return half4(0.0h, 0.0h, 0.0h, 0.0h); }
half GetCutoff()                { return _Cutoff; }
half GetSmoothness()            { return _Smoothness; }
half GetMetallic()              { return _Metallic; }
half GetBumpScale()             { return _BumpScale; }
half GetParallax()              { return 0.0h; }
half GetOcclusionStrength()     { return 1.0h; }
half GetClearCoatMask()         { return 0.0h; }
half GetClearCoatSmoothness()   { return 0.0h; }
half GetDetailAlbedoMapScale()  { return 1.0h; }
half GetDetailNormalMapScale()  { return 1.0h; }
float4 GetBaseMapST()           { return _BaseMap_ST; }
float4 GetBaseMapTexelSize()    { return _BaseMap_TexelSize; }
float4 GetDetailAlbedoMapST()   { return float4(1.0, 1.0, 0.0, 0.0); }

half4 SampleBaseMap(float2 uv)          { return SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv); }
half4 SampleBumpMap(float2 uv)          { return SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv); }
half4 SampleEmissionMap(float2 uv)      { return half4(0.0h, 0.0h, 0.0h, 0.0h); }
half4 SampleParallaxMap(float2 uv)      { return half4(0.0h, 0.0h, 0.0h, 0.0h); }
half4 SampleOcclusionMap(float2 uv)     { return half4(1.0h, 1.0h, 1.0h, 1.0h); }
half4 SampleDetailMask(float2 uv)       { return half4(0.0h, 0.0h, 0.0h, 0.0h); }
half4 SampleDetailAlbedoMap(float2 uv)  { return half4(0.5h, 0.5h, 0.5h, 1.0h); }
half4 SampleDetailNormalMap(float2 uv)  { return half4(0.5h, 0.5h, 1.0h, 1.0h); }
half4 SampleMetallicGlossMap(float2 uv) { return half4(0.0h, 0.0h, 0.0h, 0.0h); }
half4 SampleSpecGlossMap(float2 uv)     { return half4(0.0h, 0.0h, 0.0h, 0.0h); }
half4 SampleClearCoatMap(float2 uv)     { return half4(0.0h, 0.0h, 0.0h, 0.0h); }
#endif

// InitializeStandardLitSurfaceData получает от Lit только uv, положение точки ему передаёт фрагментная функция.
static float3 s_WearPositionWS;
static half3 s_WearNormalWS;

// Плоскость, на которую смотрит поверхность: x вдоль стены, y вверх, чтобы потёки шли вниз. Одна проекция вместо
// трёх дешевле втрое, а переход между плоскостями приходится на рёбра.
void WearPlane(out float2 uv, out float2 dx, out float2 dy, out half upright)
{
#if defined(_WEAR_LOCAL)
    // Размер объекта сохраняется, поворот и движение - нет: ржавчина не должна плыть по качающейся лодке.
    float4x4 m = GetObjectToWorldMatrix();
    float3 size = float3(length(m._m00_m10_m20), length(m._m01_m11_m21), length(m._m02_m12_m22));
    float3 p = TransformWorldToObject(s_WearPositionWS) * size;
    half3 n = abs(TransformWorldToObjectNormal(s_WearNormalWS));
#else
    float3 p = GetAbsolutePositionWS(s_WearPositionWS);
    half3 n = abs(s_WearNormalWS);
#endif
    // Производные считаются до выбора плоскости: на ребре uv прыгает, и видеокарта взяла бы самый мелкий мип полосой.
    float3 px = ddx(p), py = ddy(p);
    if (n.y > n.x && n.y > n.z)
    {
        uv = p.xz; dx = px.xz; dy = py.xz;
    }
    else if (n.x > n.z)
    {
        // Сдвиг, чтобы соседние стены не начинались с одного рисунка.
        uv = p.zy + float2(17.3, 0.0); dx = px.zy; dy = py.zy;
    }
    else
    {
        uv = p.xy; dx = px.xy; dy = py.xy;
    }
    upright = saturate(1.5 - 1.5 * n.y);
}

half3 SampleWearMask(float2 uv, float2 dx, float2 dy)
{
    return SAMPLE_TEXTURE2D_GRAD(_WearMask, sampler_WearMask, uv, dx, dy).rgb;
}

float2 ZoneOffset(float index)
{
    return frac(float2(index * 0.7549, index * 0.5698) + 0.137);
}

// Каждый участок читает маску со своим случайным сдвигом, соседние плавно переходят друг в друга. Просто плитка
// в мире повторяла бы одно пятно через каждые _MaskSize метров.
half3 SampleSpots(float2 uv, float2 dx, float2 dy, half wide)
{
    float zone = wide * 6.0;
    float index = floor(zone);
    half3 a = SampleWearMask(uv + ZoneOffset(index), dx, dy);
    half3 b = SampleWearMask(uv + ZoneOffset(index + 1.0), dx, dy);
    // Переход уступает более сильному пятну: иначе на границах участков пятна бледнели бы до среднего.
    half blend = smoothstep(0.2, 0.8, (half)(zone - index) + 0.3 * (b.r - a.r));
    return lerp(a, b, blend);
}

inline void InitializeStandardLitSurfaceData(float2 uv, out SurfaceData surface)
{
    surface = (SurfaceData)0;
    half4 base = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv);
    float2 wearUv = uv * _WearTiling;
    half4 wear = SAMPLE_TEXTURE2D(_WearMap, sampler_WearMap, wearUv);

    float2 plane, dx, dy;
    half upright;
    WearPlane(plane, dx, dy, upright);
    float near = 1.0 / _MaskSize;
    // Первое чтение - крупно и под углом: по нему стена делится на участки размером с пару пятен.
    float2x2 turn = float2x2(0.8829, -0.4695, 0.4695, 0.8829) * (near * 0.137);
    half wide = SampleWearMask(mul(turn, plane), mul(turn, dx), mul(turn, dy)).g;
    half3 spots = SampleSpots(plane * near, dx * near, dy * near, wide);

    half shift = (wide - 0.5) * _WearVariation + base.a * _WearEdges;
    half edge = 1.0 - _WearAmount;
    half bare = spots.r + shift + (wear.a - 0.5) * _WearBreakup;
    // На дальних мипах маска теряет резкость вместе с порогом, отдельно сглаживать край не нужно.
    bare = smoothstep(edge - _WearSoftness, edge + _WearSoftness, bare);
    half stain = smoothstep(edge - 0.12, edge + 0.16, spots.b + shift * 0.8) * (1.0 - bare) * _StainStrength * lerp(0.35, 1.0, upright);

    half3 color = base.rgb * _BaseColor.rgb;
    // Выгорание меняет оттенок, а швы и царапины плитки остаются: яркость берётся из неё.
    half3 faded = _FadeColor.rgb * (Luminance(color) / max(Luminance(_BaseColor.rgb * _FadeColor.rgb), 0.05h));
    color = lerp(color, faded, saturate(wide * 0.75 + spots.g * 0.35) * _FadeStrength);
    color = lerp(color, _StainColor.rgb * (0.6 + 0.6 * wear.a), stain);
    // Тёмная каёмка вокруг скола держит на глаз толщину краски.
    color *= 1.0 - 0.55 * bare * (1.0 - bare) * 4.0 * 0.6;

    // Крупные пятна ржавчины темнее и светлее местами, иначе на них видна мелкая плитка износа.
    surface.albedo = lerp(color, wear.rgb * (0.62 + 0.5 * spots.g), bare);
    surface.alpha = 1.0;
    surface.metallic = _Metallic * (1.0 - bare);
    surface.smoothness = lerp(_Smoothness * (1.0 - 0.5 * stain), _WearSmoothness, bare);
    half3 clean = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uv), _BumpScale);
    half3 rough = UnpackNormalScale(SAMPLE_TEXTURE2D(_WearBumpMap, sampler_WearMap, wearUv), _WearBumpScale * bare);
    // Заклёпки и швы видны и под ржавчиной: рельефы складываются, а не заменяют друг друга.
    surface.normalTS = normalize(half3(clean.xy + rough.xy, clean.z * rough.z));
    surface.occlusion = 1.0;
}

#endif
