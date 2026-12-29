// Освещение волос. Волос — тонкая нить: свет он отражает не пятном, а полосой поперёк прядей (модель Кадзии — Кея
// с двумя бликами: верхний почти белый, нижний цвета волос, как у Marschner). Ещё сквозь свободные пряди просвечивает
// солнце, а граница тени мягче, чем у твёрдого. Направление пряди и её подвижность — в цвете вершин
// (Tools/Blender/hair_flow.py). Металлические кольца на хвостах (чёрное на _QualityMask) освещаются как у Lit.
#ifndef GAME_TACTICK_HAIR_FORWARD_INCLUDED
#define GAME_TACTICK_HAIR_FORWARD_INCLUDED

#include "Assets/Models/Gear/Shaders/GearInput.hlsl"
#include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"

// Вне UnityPerMaterial, как и цвет качества: блок констант Lit не дополнить
half _Shine, _ShineWidth, _ShineShift;
half _Glow, _GlowWidth, _GlowShift;
half _Backlight, _BacklightDepth, _Wrap, _Gloss;

struct HairAttributes
{
    Attributes lit;
    half4 flow : COLOR;
};

struct HairVaryings
{
    Varyings lit;
    half3 strandWS : TEXCOORD8;
    half2 loose : TEXCOORD9; // x — свободна ли прядь, y — волосы или подложка
};

HairVaryings HairVertex(HairAttributes input)
{
    HairVaryings output = (HairVaryings)0;
    output.lit = LitPassVertex(input.lit);
    // Касательные поворачиваются вместе с костями, а с ними и прядь
    VertexNormalInputs axes = GetVertexNormalInputs(input.lit.normalOS, input.lit.tangentOS);
    half2 flow = input.flow.xy * 2.0h - 1.0h;
    output.strandWS = axes.tangentWS * flow.x + axes.bitangentWS * flow.y;
    output.loose = input.flow.zw;
    return output;
}

struct Strand
{
    half3 upper, lower;           // прядь, отклонённая к корню и к концу: блики расходятся
    half3 upperColor, lowerColor;
    half3 through;                // цвет света, прошедшего сквозь прядь
    half hair;                    // 1 — волосы, 0 — кольцо
};

half StrandShine(half3 strand, half3 halfway, half width)
{
    half along = dot(strand, halfway);
    return smoothstep(-1.0h, 0.0h, along) * pow(max(1.0h - along * along, 1e-4h), width);
}

// behind — доходит ли свет до обратной стороны пряди
half3 LightHair(BRDFData brdf, Strand strand, Light light, half behind, half3 normal, half3 view)
{
    half facing = dot(normal, light.direction);
    half hard = saturate(facing);
    half soft = saturate((facing + _Wrap) / (1.0h + _Wrap));
    half shade = light.distanceAttenuation * light.shadowAttenuation;

    half3 ring = brdf.specular * DirectBRDFSpecular(brdf, normal, light.direction, view) * hard;
    half3 halfway = SafeNormalize(light.direction + view);
    half3 shine = (StrandShine(strand.upper, halfway, _ShineWidth) * strand.upperColor
                 + StrandShine(strand.lower, halfway, _GlowWidth) * strand.lowerColor) * soft;
    half3 color = (brdf.diffuse * lerp(hard, soft, strand.hair) + lerp(ring, shine, strand.hair)) * shade;

    half against = saturate(dot(view, -SafeNormalize(light.direction + normal * 0.35h)));
    color += strand.through * (against * against * against * behind * light.distanceAttenuation);
    return color * light.color;
}

void HairFragment(HairVaryings input, FRONT_FACE_TYPE front : FRONT_FACE_SEMANTIC, out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
)
{
    Varyings lit = input.lit;
    UNITY_SETUP_INSTANCE_ID(lit);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(lit);

    half mask = SAMPLE_TEXTURE2D(_QualityMask, sampler_QualityMask, lit.uv).r;
    SurfaceData surfaceData;
    InitializeStandardLitSurfaceData(lit.uv, surfaceData);
    // Отражение неба от волос — слабое и размытое, форму рисуют блики
    surfaceData.smoothness *= lerp(1.0h, _Gloss, mask);
    LODFadeCrossFade(lit.positionCS);

    InputData inputData;
    InitializeInputData(lit, surfaceData.normalTS, inputData);
    // Пряди — открытые ленты: изнанка смотрит в другую сторону
    if (!IS_FRONT_VFACE(front, true, false))
        inputData.normalWS = -inputData.normalWS;
#if defined(_DBUFFER)
    ApplyDecalToSurfaceData(lit.positionCS, surfaceData, inputData, IsSpecularSetup());
#endif
    InitializeBakedGIData(lit, inputData);

    BRDFData brdf = InitializeBRDFData(surfaceData, IsSpecularSetup(), UseAlphaPremultiply());
    half3 normal = inputData.normalWS, view = inputData.viewDirectionWS;

    // Светлая прядь блестит сильнее тёмной щели, и край блика на каждой пряди свой, а не ровная линейка
    half tone = Luminance(surfaceData.albedo) / max(Luminance(_QualityColor.rgb), 1e-3h);
    half3 along = SafeNormalize(input.strandWS - normal * dot(input.strandWS, normal));
    half ragged = (tone - 1.0h) * 0.12h;
    half strength = saturate(tone) * input.loose.y;
    Strand strand;
    strand.hair = mask;
    strand.upper = SafeNormalize(along + normal * (_ShineShift + ragged));
    strand.lower = SafeNormalize(along + normal * (_GlowShift + ragged));
    // Тёмные волосы блестят слабее светлых, иначе чёрные становятся серыми
    half3 bright = sqrt(saturate(_QualityColor.rgb));
    strand.upperColor = lerp(bright, half3(1, 1, 1), 0.35h) * (_Shine * strength);
    strand.lowerColor = bright * (_Glow * strength);
    strand.through = bright * surfaceData.albedo * (_Backlight * input.loose.x * mask);

    half4 shadowMask = CalculateShadowMask(inputData);
    AmbientOcclusionFactor aoFactor = CreateAmbientOcclusionFactor(inputData, surfaceData, false);
    uint meshRenderingLayers = GetMeshRenderingLayer();
    Light mainLight = GetMainLight(inputData, shadowMask, aoFactor, ReceiveShadows(), false);
    MixRealtimeAndBakedGI(mainLight, normal, inputData.bakedGI);
    LightingData lighting = CreateLightingData(inputData, surfaceData);
    lighting.giColor = GlobalIllumination(brdf, CreateEmptyBRDFData(), 0.0h, inputData.bakedGI, aoFactor.indirectAmbientOcclusion,
        inputData.positionWS, normal, view, inputData.normalizedScreenSpaceUV, false, UseEnvironmentReflections());

    if (IsMatchingLightLayer(mainLight, meshRenderingLayers))
    {
        // Обратная сторона пряди всегда в своей же тени. Поэтому тень берётся чуть ближе к солнцу, за прядью:
        // под крышей и под деревом она остаётся, а сама прядь себя не гасит
        half behind = mainLight.shadowAttenuation;
#if !defined(_MAIN_LIGHT_SHADOWS_SCREEN)
        if (MainLightShadowsAvailable() && ReceiveShadows())
        {
            float3 beyond = inputData.positionWS + mainLight.direction * _BacklightDepth;
            behind = MainLightShadow(TransformWorldToShadowCoord(beyond, false), beyond, shadowMask, _MainLightOcclusionProbes, true, false);
        }
#endif
        lighting.mainLightColor = LightHair(brdf, strand, mainLight, behind, normal, view);
    }

#if defined(_ADDITIONAL_LIGHTS)
    uint pixelLightCount = GetAdditionalLightsCount();
    #if USE_CLUSTER_LIGHT_LOOP
    [loop] for (uint lightIndex = 0; lightIndex < min(URP_FP_DIRECTIONAL_LIGHTS_COUNT, MAX_VISIBLE_LIGHTS); lightIndex++)
    {
        CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
        Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor, ReceiveShadows(), false);
        if (IsMatchingLightLayer(light, meshRenderingLayers))
            lighting.additionalLightsColor += LightHair(brdf, strand, light, light.shadowAttenuation, normal, view);
    }
    #endif
    LIGHT_LOOP_BEGIN(pixelLightCount)
        Light light = GetAdditionalLight(lightIndex, inputData, shadowMask, aoFactor, ReceiveShadows(), false);
        if (IsMatchingLightLayer(light, meshRenderingLayers))
            lighting.additionalLightsColor += LightHair(brdf, strand, light, light.shadowAttenuation, normal, view);
    LIGHT_LOOP_END
#endif
#if defined(_ADDITIONAL_LIGHTS_VERTEX)
    lighting.vertexLightingColor += inputData.vertexLighting * brdf.diffuse;
#endif

    half3 color = CalculateFinalColor(lighting, 1.0h).rgb;
    color = ClampExposed(inputData.preExposureMultiplier * BlendDistanceFog(color, lit.positionCS));
    outColor = half4(color, OutputAlpha(1.0h, false));
#ifdef _WRITE_RENDERING_LAYERS
    outRenderingLayers = EncodeMeshRenderingLayer();
#endif
}

#endif
