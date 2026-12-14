Shader "SmallArena/Environment/DistantMountain"
{
    Properties
    {
        _RidgeColor ("Ridge Highlight Color", Color) = (0.580, 0.682, 0.788, 1)
        _ShadowColor ("Valley Shadow Color", Color) = (0.282, 0.369, 0.490, 1)
        _HazeColor ("Horizon Haze Color", Color) = (0.773, 0.878, 0.941, 1)
        _SunDirection ("Sun Direction", Vector) = (0.321, 0.766, -0.557, 0)
        _AerialBlend ("Aerial Perspective Blend", Range(0, 1)) = 0.50
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Geometry"
            "RenderType" = "Opaque"
            "RenderPipeline" = "UniversalPipeline"
        }
        Cull Back
        ZWrite On

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _RidgeColor;
                half4 _ShadowColor;
                half4 _HazeColor;
                float4 _SunDirection;
                half _AerialBlend;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                half4 color : COLOR;
                float fogCoord : TEXCOORD1;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = pos.positionCS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.color = input.color;
                output.fogCoord = ComputeFogFactor(pos.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 n = normalize(input.normalWS);
                float3 sunDir = normalize(_SunDirection.xyz);
                float ndl = saturate(dot(n, sunDir) * 0.5 + 0.5);
                float heightMask = input.color.r; // 0 at base, 1 at peak

                half3 rock = lerp(_ShadowColor.rgb, _RidgeColor.rgb, saturate(ndl * 0.75 + heightMask * 0.25));
                // Base mist dissolves mountain bottoms into the cloud ocean
                float baseMist = 1.0 - smoothstep(0.0, 0.42, heightMask);
                half3 col = lerp(rock, _HazeColor.rgb, saturate(_AerialBlend + baseMist * 0.55));
                col = MixFog(col, input.fogCoord);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
