// Слой боевого HUD (HudCanvas): цвет из вершин, прозрачность из атласа шрифта.
// Canvas в линейном пространстве смешивает полупрозрачное иначе, чем IMGUI, для которого подобраны цвета HUD:
// тёмные подложки светлеют, а буквы толстеют. Цвет фона шейдеру недоступен, поэтому он подбирает
// такие цвет и прозрачность, чтобы на тёмном и на светлом фоне вышло то же, что при смешивании в гамме.
Shader "Game Tactick/HUD Canvas"
{
    Properties
    {
        [PerRendererData] _MainTex ("Font Atlas", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "Queue" = "Transparent" "RenderType" = "Transparent" "IgnoreProjector" = "True" "PreviewType" = "Plane" }
        Cull Off
        ZWrite Off
        ZTest [unity_GUIZTestMode]
        Blend One OneMinusSrcAlpha

        Pass
        {
            CGPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "UnityCG.cginc"

            sampler2D _MainTex;

            struct Input
            {
                float4 vertex : POSITION;
                // В гамме: у Canvas включено vertexColorAlwaysGammaSpace
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 position : SV_POSITION;
                float4 color : COLOR;
                float2 uv : TEXCOORD0;
            };

            Varyings Vert(Input v)
            {
                Varyings o;
                o.position = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                o.uv = v.uv;
                return o;
            }

            // Тёмный и светлый фон, на которых смешивание совпадает с гаммой точно
            static const float3 DarkGround = 0.25;
            static const float3 LightGround = 0.75;

            float4 Frag(Varyings i) : SV_Target
            {
                float alpha = i.color.a * tex2D(_MainTex, i.uv).a;
                float3 tint = i.color.rgb * alpha;
                float3 onDark = GammaToLinearSpace(tint + DarkGround * (1 - alpha));
                float3 onLight = GammaToLinearSpace(tint + LightGround * (1 - alpha));
                float3 dark = GammaToLinearSpace(DarkGround);
                float3 light = GammaToLinearSpace(LightGround);
                // Доля фона одна на все каналы: по тёмному каналу, на ярком ошибка не видна
                float3 share = (onLight - onDark) / (light - dark);
                float ground = min(share.r, min(share.g, share.b));
                float3 added = max(0, (onDark + onLight - ground * (dark + light)) * 0.5);
                return float4(added, 1 - ground);
            }
            ENDCG
        }
    }
}
