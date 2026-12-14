Shader "SmallArena/Environment/WaterfallRibbon"
{
    Properties
    {
        _NoiseTex ("Foam Noise", 2D) = "white" {}
        _WaterColor ("Water Color", Color) = (0.710, 0.922, 0.980, 1)
        _FoamColor ("Foam Color", Color) = (0.969, 0.992, 1.0, 1)
        _ScrollSpeed ("Scroll Speed", Float) = 0.55
        _Opacity ("Opacity", Range(0, 1)) = 0.72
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

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_NoiseTex);
            SAMPLER(sampler_NoiseTex);

            CBUFFER_START(UnityPerMaterial)
                half4 _WaterColor;
                half4 _FoamColor;
                float _ScrollSpeed;
                half _Opacity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float fogCoord : TEXCOORD1;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = pos.positionCS;
                output.uv = input.uv;
                output.fogCoord = ComputeFogFactor(pos.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 uv1 = float2(input.uv.x * 2.5, input.uv.y * 1.4 + _Time.y * _ScrollSpeed);
                float2 uv2 = float2(input.uv.x * 4.0 + 0.37, input.uv.y * 2.2 + _Time.y * _ScrollSpeed * 1.35);
                half streak = saturate(SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uv1).r * 0.6 + SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uv2).g * 0.4);

                half edgeFade = smoothstep(0.0, 0.18, input.uv.x) * smoothstep(1.0, 0.82, input.uv.x);
                half verticalFade = smoothstep(0.0, 0.25, input.uv.y) * smoothstep(1.0, 0.90, input.uv.y);
                half3 col = lerp(_WaterColor.rgb, _FoamColor.rgb, smoothstep(0.42, 0.78, streak));
                half alpha = saturate(edgeFade * verticalFade * lerp(0.55, 1.0, streak) * _Opacity);
                col = MixFog(col, input.fogCoord);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
