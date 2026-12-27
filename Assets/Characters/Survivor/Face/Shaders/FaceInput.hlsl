// Входные данные шейдера лица: URP Lit, губы, гладкость кожи и затенение рта и ноздрей из _FaceMask (R, G, B), брови из атласа и цвет губ.
// Развёртка лица симметрична относительно середины (w у _BrowAlong), поэтому обе брови рисует одна выборка.
#ifndef GAME_TACTICK_FACE_INPUT_INCLUDED
#define GAME_TACTICK_FACE_INPUT_INCLUDED

#define InitializeStandardLitSurfaceData InitializeStandardLitSurfaceData_Lit
#include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
#undef InitializeStandardLitSurfaceData
#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

// Вне UnityPerMaterial, как в GearInput.hlsl: лицо задаёт их своим MaterialPropertyBlock
TEXTURE2D(_FaceMask);   SAMPLER(sampler_FaceMask);
TEXTURE2D(_BrowAtlas);  SAMPLER(sampler_BrowAtlas);
float4 _BrowAlong;
float4 _BrowUp;
float4 _BrowCell;
half4 _BrowColor;
half4 _LipColor;

inline void InitializeStandardLitSurfaceData(float2 uv, out SurfaceData outSurfaceData)
{
    InitializeStandardLitSurfaceData_Lit(uv, outSurfaceData);
    half3 mask = SAMPLE_TEXTURE2D(_FaceMask, sampler_FaceMask, uv).rgb;
    // Тень между губами — узкая полоска, на дальних уровнях текстуры она тает, и в уголках рта горят точки. Её читаем чётче
    mask.b = max(mask.b, SAMPLE_TEXTURE2D_BIAS(_FaceMask, sampler_FaceMask, uv, -2.5).b);
    // Как у текстуры тела: иначе по шее шёл бы шов
    outSurfaceData.metallic = 0.05h;
    outSurfaceData.smoothness = mask.g;

    // Тени и складки губ остаются: цвет краски умножается на яркость кожи под ней (0.17 — средняя яркость губ, линейная)
    half3 lips = saturate(_LipColor.rgb * (Luminance(outSurfaceData.albedo) / 0.17h));
    outSurfaceData.albedo = lerp(outSurfaceData.albedo, lips, mask.r * _LipColor.a);

    // Внутри рта и ноздрей темно при любом свете: иначе на краю губы и в ноздре горят светлые точки
    // Отражения гаснут раньше цвета: на изгибе губы и крыла носа скользящий отблеск неба виден и в неглубокой тени
    half shine = 1.0h - smoothstep(0.15h, 0.45h, mask.b);
    outSurfaceData.albedo *= 1.0h - 0.97h * smoothstep(0.42h, 0.82h, mask.b);
    outSurfaceData.occlusion *= 1.0h - 0.9h * smoothstep(0.30h, 0.75h, mask.b);
    outSurfaceData.smoothness *= shine;
    outSurfaceData.metallic *= shine;

    float3 p = float3(abs(uv.y - _BrowAlong.w), uv.x, 1.0);
    float2 brow = float2(dot(p, _BrowAlong.xyz), dot(p, _BrowUp.xyz));
    float2 inside = step(0.0, brow) * step(brow, 1.0);
    half hair = SAMPLE_TEXTURE2D(_BrowAtlas, sampler_BrowAtlas, saturate(brow) * _BrowCell.xy + _BrowCell.zw).a * inside.x * inside.y;
    outSurfaceData.albedo = lerp(outSurfaceData.albedo, _BrowColor.rgb, hair * 0.94h);
    outSurfaceData.smoothness = lerp(outSurfaceData.smoothness, 0.25h, hair);
}

#endif
