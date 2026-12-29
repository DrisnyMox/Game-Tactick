// Шейдер воды: второй сабмеш мешей чанков и узлов и океан за краем карты.
// Рассчитан на WebGL: не читает ни глубину сцены, ни кадр (в качестве Mobile их нет, а включать дорого).
// Глубину и расстояние до берега берёт из карты _WaterMap, её строит WaterMap из вокселей: при генерации и там, где вода залила вырытое.
// Цвет — из палитры биома (_VoxelPaletteTex, r цвета вершины — индекс), как у суши: на мели прозрачный,
// с глубиной гуще и темнее. Небо в отражении — кубмап материала: у каждой сцены своё небо.
// Уровень воды качается целиком, вершины по отдельности не двигаются: на стыках склеенных граней были бы щели.
// Теней вода не отбрасывает (нет прохода ShadowCaster), в глубину не пишет.
Shader "NoobGenerals/VoxelWater"
{
    Properties
    {
        [Header(Color)]
        _ColorBrightness ("Яркость цвета палитры", Range(0.5, 2)) = 1
        _Absorption ("Мутность: плотность на метр пути", Range(0.1, 4)) = 1.7
        _DeepDarken ("Темнее на глубине", Range(0, 1)) = 0.7
        [Header(Waves)]
        [NoScaleOffset] [Normal] _WaveMap ("Рябь (нормали)", 2D) = "bump" {}
        _WaveScale ("Размер ряби, м", Range(1, 12)) = 3.4
        _WaveStrength ("Сила ряби", Range(0, 1.5)) = 0.34
        _SwellStrength ("Сила зыби", Range(0, 1.5)) = 0.2
        _WaveSpeed ("Скорость", Range(0, 3)) = 1
        _Level ("Уровень ниже верха вокселя, м", Range(0, 0.2)) = 0.06
        _Tide ("Качание уровня, м", Range(0, 0.05)) = 0.018
        [Header(Reflection)]
        [NoScaleOffset] _SkyCube ("Небо", Cube) = "grey" {}
        _Reflection ("Сила отражения неба", Range(0, 1)) = 0.9
        _Specular ("Сила блика солнца", Range(0, 8)) = 1.2
        _Shininess ("Резкость блика", Range(16, 1024)) = 900
        [Header(Shore and bottom)]
        [NoScaleOffset] _DetailMap ("Пена (r), каустика (g), шум (b)", 2D) = "black" {}
        _Foam ("Пена у берега", Range(0, 1)) = 0.9
        _FoamColor ("Цвет пены", Color) = (1, 0.991, 0.968, 1)
        _FoamWidth ("Ширина прибоя, м", Range(0.3, 3.5)) = 3
        _Caustics ("Солнечные блики на дне", Range(0, 2)) = 0.7
    }

    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            // Цвет уже умножен на непрозрачность: отражение, пена и блики видны и там, где сама вода прозрачна
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Back

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half _ColorBrightness;
                half _Absorption;
                half _DeepDarken;
                float _WaveScale;
                half _WaveStrength;
                half _SwellStrength;
                float _WaveSpeed;
                float _Level;
                float _Tide;
                half _Reflection;
                half _Specular;
                half _Shininess;
                half _Foam;
                half4 _FoamColor;
                float _FoamWidth;
                half _Caustics;
            CBUFFER_END

            TEXTURE2D(_VoxelPaletteTex);
            TEXTURE2D(_WaveMap);    SAMPLER(sampler_WaveMap);
            TEXTURE2D(_DetailMap);  SAMPLER(sampler_DetailMap);
            TEXTURECUBE(_SkyCube);  SAMPLER(sampler_SkyCube);
            // Карта воды: r — глубина, g — расстояние до берега. Ставит WaterMap
            TEXTURE2D(_WaterMap);   SAMPLER(sampler_WaterMap);
            // xy — угол карты в мире, zw — 1 / размер
            float4 _WaterMapRect;
            // Сколько метров в единице r и g
            float4 _WaterMapScale;

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half3 albedo : TEXCOORD2;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                float3 positionWS = TransformObjectToWorld(input.positionOS.xyz);
                positionWS.y += _Tide * sin(_Time.y * 0.9) - _Level;
                output.positionWS = positionWS;
                output.positionCS = TransformWorldToHClip(positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                // Цвет у всей грани один: читать палитру на каждый пиксель незачем
                int paletteIndex = (int)round(input.color.r * 255.0);
                output.albedo = LOAD_TEXTURE2D_LOD(_VoxelPaletteTex, int2(paletteIndex, 0), 0).rgb * _ColorBrightness;
                return output;
            }

            // Слой ряби: плитка size метров, повёрнутая направлением dir, едет вдоль него.
            // frac держит сдвиг малым: за час игры на mediump иначе пропала бы точность
            half2 WaveLayer(float2 p, float2 dir, float size, float speed)
            {
                float2 uv = float2(dot(p, dir), dot(p, float2(-dir.y, dir.x))) / size;
                uv.x -= frac(_Time.y * _WaveSpeed * speed / size);
                half2 slope = UnpackNormal(SAMPLE_TEXTURE2D(_WaveMap, sampler_WaveMap, uv)).xy;
                // Наклон — обратно в оси мира
                return slope.x * half2(dir) + slope.y * half2(-dir.y, dir.x);
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 positionWS = input.positionWS;
                float2 p = positionWS.xz;
                float3 toCamera = GetCameraPositionWS() - positionWS;
                float viewRange = length(toCamera);
                half3 viewDirWS = toCamera / viewRange;

                // Соседние воксели смешивает фильтр текстуры: ступеньки дна в цвете воды не видны
                half2 water = SAMPLE_TEXTURE2D(_WaterMap, sampler_WaterMap, (p - _WaterMapRect.xy) * _WaterMapRect.zw).rg;
                float depth = water.r * _WaterMapScale.x;
                float shore = water.g * _WaterMapScale.y;

                // Рябь: две мелкие плитки навстречу под углом и крупная зыбь. Размеры не кратны, повтора не видно.
                // У берега вода спокойнее. Бока воды (у обрывов и воронок) ровные
                half up = saturate(input.normalWS.y);
                half calm = lerp(0.45, 1.0, saturate(shore * 0.4));
                half2 ripple = WaveLayer(p, float2(0.8290, 0.5592), _WaveScale, 0.42);
                ripple += WaveLayer(p, float2(-0.4067, 0.9135), _WaveScale * 1.73, 0.61);
                half2 swell = WaveLayer(p, float2(0.9816, -0.1908), _WaveScale * 7.3, 1.35);
                // Вдали рябь слабее: там в кадр попадают сотни плиток, и повтор стал бы заметен
                half2 slope = (ripple * (_WaveStrength * lerp(1.0, 0.45, saturate(viewRange * 0.005))) + swell * _SwellStrength) * calm * up;
                half3 normalWS = normalize(input.normalWS + half3(slope.x, 0, slope.y));

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(positionWS));
                half shadow = mainLight.shadowAttenuation;

                // Путь взгляда в воде: луч преломляется, поэтому даже вскользь длиннее глубины не больше чем в 1,5 раза
                half3 refracted = refract(-viewDirWS, input.normalWS, 0.75);
                half down = max(-refracted.y, 0.5);
                half path = depth / down;
                half opacity = 1.0 - exp(-path * _Absorption);
                // Край карты и океан за ним: дна там нет, вода непрозрачна
                opacity = max(opacity, smoothstep(0.55, 0.95, water.r));

                // Собственный цвет воды: свет, рассеянный в толще. Тень на нём слабее, чем на твёрдом
                half deep = 1.0 - exp(-depth * 0.8);
                half3 body = input.albedo * lerp(half3(1, 1, 1), input.albedo, deep * _DeepDarken);
                // На мели толщу подсвечивает снизу светлое дно: без этого бирюза поверх песка выходит серой
                body *= lerp(1.75, 1.0, deep);
                half sunUp = saturate(mainLight.direction.y);
                half facing = saturate(dot(normalWS, mainLight.direction));
                half3 light = mainLight.color * (0.35 * sunUp + 0.45 * facing) * lerp(0.45, 1.0, shadow) + SampleSH(half3(0, 1, 0)) * 0.75;
                half3 color = body * light * opacity;

                // Производные — до ветвлений: внутри них WebGL считать их не обязан
                float2 dx = ddx(p), dy = ddy(p);

                // Каустика: свет, собранный рябью на дне. Точка дна — там, куда пришёл преломлённый взгляд
                UNITY_BRANCH
                if (opacity < 0.9 && viewRange < 45.0 && up > 0.5)
                {
                    float2 bottom = p + refracted.xz / down * depth + slope * 0.6;
                    float2 uvA = bottom * 0.31 + frac(_Time.y * _WaveSpeed * float2(0.021, 0.013));
                    float2 uvB = float2(bottom.y, -bottom.x) * 0.243 + frac(_Time.y * _WaveSpeed * float2(-0.017, 0.019));
                    half a = SAMPLE_TEXTURE2D_GRAD(_DetailMap, sampler_DetailMap, uvA, dx * 0.31, dy * 0.31).g;
                    half b = SAMPLE_TEXTURE2D_GRAD(_DetailMap, sampler_DetailMap, uvB, dx * 0.243, dy * 0.243).g;
                    // Меньшая из двух сеток: прожилки вспыхивают и гаснут, а не едут картинкой
                    half web = min(a, b);
                    half focus = saturate(depth * 5.0) * saturate((45.0 - viewRange) * 0.05);
                    color += mainLight.color * half3(0.95, 1.0, 0.85) * (web * web * _Caustics * focus * shadow * sunUp * (1.0 - opacity));
                }

                // Отражение неба. Вдали пиксель накрывает много волн: наклоны усредняются, отражение не доходит до зеркала
                half grazing = 1.0 - saturate(dot(normalWS, viewDirWS));
                half grazing2 = grazing * grazing;
                half fresnel = (0.02 + 0.98 * grazing2 * grazing2 * grazing) * _Reflection;
                half3 reflected = reflect(-viewDirWS, normalWS);
                // Ниже горизонта неба нет: такой луч попал бы в соседнюю волну
                reflected.y = abs(reflected.y) + 0.02;
                half3 sky = SAMPLE_TEXTURECUBE_LOD(_SkyCube, sampler_SkyCube, reflected, 1.0).rgb;
                color = lerp(color, sky, fresnel);
                half alpha = lerp(opacity, 1.0, fresnel);

                // Дорожка солнца: вдали блик шире и слабее, иначе одиночные пиксели мигают
                half farness = saturate(viewRange * 0.012);
                half shininess = lerp(_Shininess, _Shininess * 0.12, farness);
                half3 halfDir = normalize(mainLight.direction + viewDirWS);
                half glint = pow(saturate(dot(normalWS, halfDir)), shininess) * _Specular * lerp(1.0, 0.3, farness) * shadow;
                color += mainLight.color * glint;

                // Прибой: кайма у самой кромки и гребни, которые идут к берегу и рвутся на кружево
                UNITY_BRANCH
                if (shore < _FoamWidth && up > 0.5)
                {
                    half noise = SAMPLE_TEXTURE2D_GRAD(_DetailMap, sampler_DetailMap, p * 0.071, dx * 0.071, dy * 0.071).b;
                    float2 foamUv = p * 0.43 + slope * 0.25 + frac(_Time.y * _WaveSpeed * float2(0.011, -0.017));
                    half lace = SAMPLE_TEXTURE2D_GRAD(_DetailMap, sampler_DetailMap, foamUv, dx * 0.43, dy * 0.43).r;

                    half fade = saturate(1.0 - shore / _FoamWidth);
                    float breath = sin(_Time.y * _WaveSpeed * 0.8 + noise * 9.0);
                    half rim = 1.0 - smoothstep(0.05, 0.50 + 0.18 * breath, shore);
                    // Фаза растёт со временем, гребень едет к меньшему shore. Перед гребнем край резкий, за ним — хвост
                    float phase = frac(shore * 0.75 + _Time.y * _WaveSpeed * 0.14 + noise * 1.4);
                    half crest = smoothstep(0.0, 0.08, phase) * (1.0 - smoothstep(0.08, 0.55, phase)) * fade * smoothstep(0.2, 0.5, noise);
                    half amount = max(rim * 0.8, crest) * _Foam;
                    half foam = smoothstep(0.9 - amount, 1.2 - amount, lace) * saturate(amount * 2.5);

                    half3 foamColor = _FoamColor.rgb * (mainLight.color * (sunUp * lerp(0.35, 1.0, shadow)) + SampleSH(half3(0, 1, 0)) * 0.6);
                    color = lerp(color, foamColor, foam);
                    alpha = lerp(alpha, 1.0, foam);
                }

                // Туман считается на пиксель: у полос океана вершины в километре друг от друга
                float fogFactor = ComputeFogFactorZ0ToFar(max(-TransformWorldToView(positionWS).z - _ProjectionParams.y, 0));
                color = MixFogColor(color, unity_FogColor.rgb * alpha, fogFactor);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
