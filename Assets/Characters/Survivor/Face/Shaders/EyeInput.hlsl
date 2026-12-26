// Входные данные шейдера глаза: рисунок радужки (альфа карты) красится в цвет глаз, белок остаётся как есть.
// Верх глаза темнее: на него падает тень века, сам по себе шар под веком выглядел бы наклейкой.
#ifndef GAME_TACTICK_EYE_INPUT_INCLUDED
#define GAME_TACTICK_EYE_INPUT_INCLUDED

// Отражение неба делило зрачок пополам линией горизонта: вместо него блик нарисован
#define _ENVIRONMENTREFLECTIONS_OFF 1
#define InitializeStandardLitSurfaceData InitializeStandardLitSurfaceData_Lit
#include "Packages/com.unity.render-pipelines.universal/Shaders/LitInput.hlsl"
#undef InitializeStandardLitSurfaceData

half4 _IrisColor;

inline void InitializeStandardLitSurfaceData(float2 uv, out SurfaceData outSurfaceData)
{
    InitializeStandardLitSurfaceData_Lit(uv, outSurfaceData);
    half4 map = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uv);
    // Рисунок серый, его средняя яркость около 0.3 (линейная)
    outSurfaceData.albedo = lerp(map.rgb, saturate(map.rgb * _IrisColor.rgb * 3.2h), map.a);
    half lid = smoothstep(0.52h, 0.74h, uv.y) * 0.55h;
    half corner = smoothstep(0.30h, 0.48h, abs(uv.x - 0.5h)) * 0.30h;
    outSurfaceData.albedo *= (1.0h - lid) * (1.0h - corner);
    half glint = smoothstep(0.042h, 0.026h, length((uv - float2(0.445, 0.575)) * float2(1.0, 0.85)));
    glint += 0.35h * smoothstep(0.024h, 0.012h, length(uv - float2(0.565, 0.43)));
    outSurfaceData.albedo = lerp(outSurfaceData.albedo, 1.0h, saturate(glint) * 0.9h);
    outSurfaceData.alpha = 1.0h;
    outSurfaceData.metallic = 0.0h;
    outSurfaceData.smoothness = _Smoothness;
}

#endif
