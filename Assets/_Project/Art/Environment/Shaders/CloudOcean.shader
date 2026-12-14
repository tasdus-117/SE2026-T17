Shader "SmallArena/Environment/CloudOcean"
{
    Properties
    {
        _NoiseTex ("Cloud Ocean Noise", 2D) = "white" {}
        _CrestColor ("Sunlit Crest Color", Color) = (0.937, 0.969, 0.996, 1)
        _MidColor ("Cloud Mid Color", Color) = (0.580, 0.690, 0.792, 1)
        _TroughColor ("Deep Trough Color", Color) = (0.118, 0.161, 0.231, 1)
        _ScrollA ("Layer A Scroll", Vector) = (0.008, 0.004, 3.2, 0)
        _ScrollB ("Layer B Scroll", Vector) = (-0.005, 0.007, 5.8, 0)
        _Opacity ("Opacity", Range(0, 1)) = 0.86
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
        Cull Back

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
                half4 _CrestColor;
                half4 _MidColor;
                half4 _TroughColor;
                float4 _ScrollA;
                float4 _ScrollB;
                half _Opacity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
                float fogCoord : TEXCOORD1;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = pos.positionCS;
                output.uv = input.uv;
                output.color = input.color;
                output.fogCoord = ComputeFogFactor(pos.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 uvA = input.uv * _ScrollA.z + _Time.y * _ScrollA.xy;
                float2 uvB = input.uv * _ScrollB.z + _Time.y * _ScrollB.xy;
                half nA = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uvA).r;
                half nB = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uvB).g;
                half billow = saturate(nA * 0.62 + nB * 0.38);

                half3 col = lerp(_TroughColor.rgb, _MidColor.rgb, smoothstep(0.18, 0.56, billow));
                col = lerp(col, _CrestColor.rgb, smoothstep(0.52, 0.88, billow));

                // Smooth radial horizon fade driven by vertex color alpha
                half alpha = saturate(input.color.a * lerp(0.72, 1.0, billow) * _Opacity);
                col = MixFog(col, input.fogCoord);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
