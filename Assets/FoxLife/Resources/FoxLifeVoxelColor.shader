// Вокселы с цветом в вершинах (земля, трава, цветы): в цвете уже учтены оттенок и затенение углов. URP.
Shader "FoxLife/VoxelColor"
{
    Properties
    {
        _Glossiness ("Smoothness", Range(0,1)) = 0.06
        _LodClip ("Far view (clip near camera)", Float) = 0
        _TopTex ("Top colors of a terrain chunk", 2D) = "white" {}
        _TopOrigin ("Chunk corner (x, z) and 1/size", Vector) = (0, 0, 1, 0)
        _DepthBias ("Depth bias layer", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "RenderPipeline"="UniversalPipeline" }

        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        CBUFFER_START(UnityPerMaterial)
            half _Glossiness;
            float _LodClip;
            float4 _TopOrigin;
            float _DepthBias;
        CBUFFER_END

        // Дальний лес исчезает целым растением вместе с его ближней плиткой.
        // Для остальных видов маска по-прежнему выбирается в мировой точке пикселя.
        float3 FoxVoxelLodPosition(float3 wp, float2 ownerCenter)
        {
            return _LodClip > 1.5 && _LodClip < 2.5 ? float3(ownerCenter.x, wp.y, ownerCenter.y) : wp;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode"="UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT _SHADOWS_SOFT_LOW _SHADOWS_SOFT_MEDIUM _SHADOWS_SOFT_HIGH
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #include "FoxLit.hlsl"

            struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; float2 uv : TEXCOORD0; float2 ownerCenter : TEXCOORD1; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                half4 color : COLOR;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float fogCoord : TEXCOORD2;
                float top : TEXCOORD3;   // 1 — слитая верхняя грань земли: цвет воксела берём из текстуры куска
                float2 ownerCenter : TEXCOORD4;
            };

            TEXTURE2D(_TopTex); SAMPLER(sampler_TopTex);

            Varyings vert (Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                // слой глубины постройки: сдвиг вдоль луча взгляда (на экране не виден) — у двух построек, чьи грани
                // совпали, всегда одна и та же побеждает, без мерцания (Landmarks задаёт слой по виду и номеру места)
                o.positionCS = TransformWorldToHClip(FoxDepthBias(o.positionWS, _DepthBias));
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = v.color;
                o.top = v.uv.x;
                o.ownerCenter = v.ownerCenter;
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            float _FoxNightGlow; // 0 днём, 1 ночью: окна, фонари и кристаллы светятся (альфа цвета < 1)

            half4 frag (Varyings i) : SV_Target
            {
                FoxLodClip(_LodClip, FoxVoxelLodPosition(i.positionWS, i.ownerCenter));
                half3 c;
                if (i.top > 0.5)
                {
                    // верх куска земли: грань слита из многих столбиков, цвет каждого 25-см воксела — из текстуры куска
                    // (пиксель на столбик), а в цвете вершины — только тень угла, с тем же прохладным оттенком
                    float2 uv = (i.positionWS.xz - _TopOrigin.xy) * _TopOrigin.z;
                    half3 baseC = SAMPLE_TEXTURE2D_LOD(_TopTex, sampler_TopTex, saturate(uv), 0).rgb;
                    half ao = SRGBToLinear(i.color.rrr).r;
                    c = baseC * pow(max(ao, 1e-3), half3(1.2, 1.04, 0.82));
                }
                else c = SRGBToLinear(i.color.rgb);
                // трава (зелёный цвет) меняется со временем года, снег ложится на всё, что смотрит вверх
                half grass = saturate((c.g - max(c.r, c.b) * 1.05) * 12);
                half lum = dot(c, half3(0.3, 0.59, 0.11));
                c = lerp(c, lum * half3(0.92, 0.85, 0.45) * 1.7, _FoxAutumn * grass * 0.3);
                c *= lerp(half3(1, 1, 1), (half3)_FoxFoliageTint.rgb, grass);
                c = FoxSeason(c, FoxSafeNormal(i.normalWS), 0, 0, 1);
                half glow = saturate((1 - i.color.a) / 0.9);
                half3 em = c * glow * (0.12 + _FoxNightGlow * 2.6);
                return FoxShade(c, 1, _Glossiness, em, i.positionWS, FoxSafeNormal(i.normalWS), i.positionCS, i.fogCoord);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma vertex ShadowPassVertex
            #pragma fragment ShadowPassFragment
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #include "Packages/com.unity.render-pipelines.universal/Shaders/ShadowCasterPass.hlsl"
            ENDHLSL
        }

        Pass
        {
            // глубина — с тем же вырезом упрощённых видов, иначе спрятанный дальний вид закрыл бы подробную землю
            Name "DepthOnly"
            Tags { "LightMode"="DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma vertex dv
            #pragma fragment df
            #include "FoxLit.hlsl"
            struct DA { float4 positionOS : POSITION; float2 ownerCenter : TEXCOORD1; };
            struct DV { float4 positionCS : SV_POSITION; float3 wp : TEXCOORD0; float2 ownerCenter : TEXCOORD1; };
            DV dv (DA v) { DV o; o.wp = TransformObjectToWorld(v.positionOS.xyz); o.ownerCenter = v.ownerCenter; o.positionCS = TransformWorldToHClip(FoxDepthBias(o.wp, _DepthBias)); return o; }
            half df (DV i) : SV_Target { FoxLodClip(_LodClip, FoxVoxelLodPosition(i.wp, i.ownerCenter)); return i.positionCS.z; }
            ENDHLSL
        }
    }
}
