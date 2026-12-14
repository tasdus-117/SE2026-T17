Shader "SmallArena/Environment/SoftCloud"
{
    Properties
    {
        _MainTex ("Cloud Puff Texture", 2D) = "white" {}
        _SunTopColor ("Sun-Facing Top Color", Color) = (1.0, 0.984, 0.922, 1)
        _MidtoneColor ("Sky Midtone Color", Color) = (0.796, 0.835, 0.882, 1)
        _UndersideColor ("Slate Underside Color", Color) = (0.392, 0.455, 0.545, 1)
        _SunDirection ("Sun Direction", Vector) = (0.321, 0.766, -0.557, 0)
        _Opacity ("Opacity", Range(0, 1)) = 0.92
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

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);

            CBUFFER_START(UnityPerMaterial)
                float4 _MainTex_ST;
                half4 _SunTopColor;
                half4 _MidtoneColor;
                half4 _UndersideColor;
                float4 _SunDirection;
                half _Opacity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0;
                half4 color : COLOR;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half4 color : COLOR;
                float fogCoord : TEXCOORD2;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = pos.positionCS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                output.color = input.color;
                output.fogCoord = ComputeFogFactor(pos.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                float3 n = normalize(input.normalWS);
                float3 sunDir = normalize(_SunDirection.xyz);
                float ndl = saturate(dot(n, sunDir) * 0.5 + 0.5);
                float upBias = saturate(n.y * 0.5 + 0.5);
                float lightFactor = saturate(lerp(upBias, ndl, 0.55) * 0.65 + input.color.r * 0.35);

                half3 col = lerp(_UndersideColor.rgb, _MidtoneColor.rgb, smoothstep(0.08, 0.55, lightFactor));
                col = lerp(col, _SunTopColor.rgb, smoothstep(0.48, 0.92, lightFactor));
                col = lerp(col, _SunTopColor.rgb, tex.r * 0.12);

                half alpha = saturate(tex.a * input.color.a * _Opacity);
                col = MixFog(col, input.fogCoord);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
