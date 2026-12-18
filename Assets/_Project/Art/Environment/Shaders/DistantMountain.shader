Shader "SmallArena/Environment/DistantMountain"
{
    Properties
    {
        _RidgeColor ("Ridge Highlight Color", Color) = (0.580, 0.725, 0.863, 1)
        _ShadowColor ("Valley Shadow Color", Color) = (0.314, 0.435, 0.612, 1)
        _SnowColor ("Sunlit Snow Peak Color", Color) = (0.965, 0.980, 1.0, 1)
        _HazeColor ("Horizon Haze Color", Color) = (0.796, 0.906, 0.973, 1)
        _SunDirection ("Sun Direction", Vector) = (0.321, 0.766, -0.557, 0)
        _AerialBlend ("Aerial Perspective Blend", Range(0, 1)) = 0.46
        _UseVertexTint ("Tinted distant scenery", Float) = 0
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
                half4 _SnowColor;
                half4 _HazeColor;
                float4 _SunDirection;
                half _AerialBlend;
                half _UseVertexTint;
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
                half haze : TEXCOORD2;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = pos.positionCS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.color = input.color;
                output.fogCoord = ComputeFogFactor(pos.positionCS.z);
                output.haze = smoothstep(95.0, 340.0, distance(pos.positionWS, _WorldSpaceCameraPos));
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 n = normalize(input.normalWS);
                float3 sunDir = normalize(_SunDirection.xyz);
                float ndl = saturate(dot(n, sunDir) * 0.5 + 0.5);
                if (_UseVertexTint > 0.5)
                {
                    half3 garden = input.color.rgb * lerp(0.47, 1.70, ndl);
                    return half4(lerp(garden, _HazeColor.rgb, _AerialBlend + input.haze * 0.64), 1);
                }
                float heightMask = input.color.r; // 0 at base, 1 at peak
                float peakFactor = input.color.g; // normalized tall-peak indicator

                // Stylized crisp ridge shading with soft toon step
                float lit = smoothstep(0.18, 0.86, ndl * 0.72 + heightMask * 0.28);
                half3 rock = lerp(_ShadowColor.rgb, _RidgeColor.rgb, lit);

                // Sunlit alpine snow caps on higher peaks & upward-facing slopes
                float upSlope = saturate(n.y * 0.5 + 0.5);
                float snowMask = smoothstep(0.66, 0.90, heightMask * (0.78 + 0.28 * peakFactor)) * smoothstep(0.28, 0.72, upSlope + ndl * 0.35);
                rock = lerp(rock, _SnowColor.rgb, snowMask * 0.78);

                // Base cloud-mist smoothly dissolves mountain bottoms into the cloud ocean
                float baseMist = 1.0 - smoothstep(0.0, 0.44, heightMask);
                float aerial = saturate(_AerialBlend * (1.0 - snowMask * 0.25) + baseMist * 0.62);
                half3 col = lerp(rock, _HazeColor.rgb, aerial);
                col = MixFog(col, input.fogCoord);
                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
