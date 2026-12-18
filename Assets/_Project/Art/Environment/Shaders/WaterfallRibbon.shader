Shader "SmallArena/Environment/WaterfallRibbon"
{
    Properties
    {
        _NoiseTex ("Foam Noise", 2D) = "white" {}
        _WaterColor ("Water Color", Color) = (0.490, 0.875, 0.980, 1)
        _DeepWaterColor ("Deep Cascade Color", Color) = (0.240, 0.690, 0.890, 1)
        _FoamColor ("Foam Color", Color) = (0.985, 0.996, 1.0, 1)
        _ScrollSpeed ("Scroll Speed", Float) = 0.62
        _Opacity ("Opacity", Range(0, 1)) = 0.80
        [Toggle(_MEADOW_EFFECTS)] _MeadowEffects ("Meadow foam and mist", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Transparent"
            "RenderType" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma shader_feature_local _MEADOW_EFFECTS

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_NoiseTex);
            SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _WaterColor;
                half4 _DeepWaterColor;
                half4 _FoamColor;
                float _ScrollSpeed;
                half _Opacity;
                float _MeadowEffects;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float2 effect : TEXCOORD1;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float fogCoord : TEXCOORD1;
                #if defined(_MEADOW_EFFECTS)
                half effect : TEXCOORD2;
                #endif
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                #if defined(_MEADOW_EFFECTS)
                output.effect = input.effect.x;
                if (input.effect.x > 1.5)
                {
                    float2 corner = (input.uv - 0.5) * float2(input.effect.y, input.effect.y * 0.48);
                    float3 displacement = mul((float3x3)UNITY_MATRIX_I_V, float3(corner, 0));
                    pos.positionWS = TransformObjectToWorld(input.positionOS.xyz - float3(corner, 0)) + displacement;
                    pos.positionCS = TransformWorldToHClip(pos.positionWS);
                }
                #endif
                output.positionCS = pos.positionCS;
                output.uv = input.uv;
                output.fogCoord = ComputeFogFactor(pos.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                #if defined(_MEADOW_EFFECTS)
                if (input.effect > 0.5)
                {
                    half radial = saturate(1.0 - length(input.uv * 2 - 1));
                    half noise = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex,
                        input.uv * 3 + float2(_Time.y * .15, _Time.y * .24)).r;
                    half mist = step(1.5, input.effect);
                    half alpha = smoothstep(0.03, 0.68, radial) * lerp(.34, .13, mist) * lerp(.65, 1, noise);
                    return half4(MixFog(_FoamColor.rgb, input.fogCoord), alpha);
                }
                #endif

                // Two-speed cascading foam ribbons using FBM (R) and high-freq foam streaks (B)
                float2 uv1 = float2(input.uv.x * 2.4, input.uv.y * 1.5 + _Time.y * _ScrollSpeed);
                float2 uv2 = float2(input.uv.x * 4.8 + 0.31, input.uv.y * 2.6 + _Time.y * _ScrollSpeed * 1.48);
                half n1 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uv1).r;
                half n2 = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uv2).b;
                half streak = saturate(n1 * 0.52 + n2 * 0.48);

                // White frothy lip at top (v ~ 1) + misty splash plume near bottom (v ~ 0)
                half topLipFoam = smoothstep(0.84, 0.97, input.uv.y);
                half bottomMist = (1.0 - smoothstep(0.0, 0.30, input.uv.y)) * lerp(0.65, 1.0, n1);
                half foamMask = saturate(smoothstep(0.46, 0.78, streak) + topLipFoam * 0.75 + bottomMist * 0.55);

                half edgeFade = smoothstep(0.0, 0.16, input.uv.x) * smoothstep(1.0, 0.84, input.uv.x);
                half verticalFade = smoothstep(0.0, 0.20, input.uv.y) * smoothstep(1.0, 0.93, input.uv.y);

                #if defined(_MEADOW_EFFECTS)
                // The ribbon's v coordinate decreases downhill. Positive time offset moves highlights downhill.
                verticalFade = smoothstep(0.0, .08, input.uv.y) * smoothstep(1.04, .91, input.uv.y);
                foamMask = saturate(foamMask + smoothstep(.42, .75, n2) * .28);
                #endif
                half3 baseWater = lerp(_DeepWaterColor.rgb, _WaterColor.rgb, saturate(0.35 + input.uv.y * 0.45 + n1 * 0.25));
                half3 col = lerp(baseWater, _FoamColor.rgb, foamMask);
                half alpha = saturate(edgeFade * verticalFade * lerp(0.62, 1.0, foamMask) * _Opacity);
                col = MixFog(col, input.fogCoord);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
