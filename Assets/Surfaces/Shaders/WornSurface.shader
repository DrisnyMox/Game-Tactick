// Изношенная поверхность без повторов: плитка несёт только то, что должно повторяться (листы, швы, заклёпки),
// а ржавчину, потёки и выгорание кладёт маска по мировым координатам. Освещение и проходы - как у URP Lit.
// Слои считает скилл game-texture (metal_base, rust, wear_mask), материал собирает Tools/Unity/SetupWornSurface.cs.
Shader "Game Tactick/Worn Surface"
{
    Properties
    {
        [Header(Base)]
        [MainTexture] _BaseMap("Чистая плитка (альфа - где износ раньше)", 2D) = "white" {}
        [MainColor] _BaseColor("Цвет", Color) = (1,1,1,1)
        [NoScaleOffset] [Normal] _BumpMap("Рельеф плитки", 2D) = "bump" {}
        _BumpScale("Сила рельефа", Range(0, 2)) = 1
        _Smoothness("Гладкость", Range(0, 1)) = 0.4
        _Metallic("Металл", Range(0, 1)) = 0
        _FadeColor("Цвет выгоревшей краски", Color) = (0.55, 0.76, 0.76, 1)
        _FadeStrength("Выгорание", Range(0, 1)) = 0.5

        [Header(Wear)]
        [NoScaleOffset] _WearMap("Износ (альфа - высота)", 2D) = "gray" {}
        [NoScaleOffset] [Normal] _WearBumpMap("Рельеф износа", 2D) = "bump" {}
        _WearBumpScale("Сила рельефа износа", Range(0, 2)) = 1
        _WearTiling("Повторов износа на плитку", Float) = 2
        _WearSmoothness("Гладкость износа", Range(0, 1)) = 0.1
        [NoScaleOffset] _WearMask("Маска мест", 2D) = "gray" {}
        _MaskSize("Размер маски, м", Float) = 5
        _WearAmount("Сколько износа", Range(0, 1)) = 0.08
        _WearEdges("Тянется к швам", Range(0, 1)) = 0.3
        _WearVariation("Разница между местами", Range(0, 1)) = 0.4
        _WearBreakup("Рваный край", Range(0, 1)) = 0.2
        _WearSoftness("Мягкость края", Range(0.005, 0.2)) = 0.02
        _StainColor("Цвет потёков", Color) = (0.42, 0.19, 0.07, 1)
        _StainStrength("Потёки", Range(0, 1)) = 0.6
        [Toggle(_WEAR_LOCAL)] _WearLocal("Предмет движется (маска по самому предмету)", Float) = 0

        [HideInInspector] _Cutoff("", Float) = 0.5
        [Enum(UnityEngine.Rendering.CullMode)] _Cull("Cull", Float) = 2
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
            "UniversalMaterialType" = "Lit"
            "IgnoreProjector" = "True"
        }
        LOD 300

        HLSLINCLUDE
        #define _NORMALMAP 1
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex LitPassVertex
            #pragma fragment WornFragment

            #pragma shader_feature_local_fragment _WEAR_LOCAL

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ EVALUATE_SH_MIXED EVALUATE_SH_VERTEX
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BLENDING
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_BOX_PROJECTION
            #pragma multi_compile_fragment _ _REFLECTION_PROBE_ATLAS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _DBUFFER_MRT1 _DBUFFER_MRT2 _DBUFFER_MRT3
            #pragma multi_compile_fragment _ _LIGHT_COOKIES
            #pragma multi_compile _ _LIGHT_LAYERS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"

            #pragma multi_compile _ LIGHTMAP_SHADOW_MIXING
            #pragma multi_compile _ SHADOWS_SHADOWMASK
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_fragment _ DEBUG_DISPLAY
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Fog.hlsl"
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/ProbeVolumeVariants.hlsl"

            #pragma multi_compile_instancing
            #pragma instancing_options renderinglayer

            #include "WornSurfaceInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitForwardPass.hlsl"

            void WornFragment(
                Varyings input
                , out half4 outColor : SV_Target0
            #ifdef _WRITE_RENDERING_LAYERS
                , out uint outRenderingLayers : SV_Target1
            #endif
            )
            {
                UNITY_SETUP_INSTANCE_ID(input);
                s_WearPositionWS = input.positionWS;
                s_WearNormalWS = input.normalWS;
                LitPassFragment(input, outColor
            #ifdef _WRITE_RENDERING_LAYERS
                    , outRenderingLayers
            #endif
                );
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment

            #pragma multi_compile_instancing
            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            #include "WornSurfaceInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthOnlyVertex
            #pragma fragment DepthOnlyFragment

            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #pragma multi_compile_instancing

            #include "WornSurfaceInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/DepthOnlyPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            Cull[_Cull]

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex DepthNormalsVertex
            #pragma fragment DepthNormalsFragment

            #pragma multi_compile _ LOD_FADE_CROSSFADE
            #include_with_pragmas "Packages/com.unity.render-pipelines.universal/ShaderLibrary/RenderingLayers.hlsl"
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_instancing

            #include "WornSurfaceInput.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/Shaders/LitDepthNormalsPass.hlsl"
            ENDHLSL
        }
    }

    FallBack "Hidden/Universal Render Pipeline/FallbackError"
}
