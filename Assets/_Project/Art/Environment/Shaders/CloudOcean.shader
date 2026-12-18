Shader "SmallArena/Environment/CloudOcean"
{
    Properties
    {
        _NoiseTex ("Cloud Ocean Noise", 2D) = "white" {}
        _CrestColor ("Sunlit Crest Color", Color) = (0.980, 0.992, 1.0, 1)
        _MidColor ("Cloud Mid Color", Color) = (0.725, 0.863, 0.957, 1)
        _TroughColor ("Deep Trough Color", Color) = (0.420, 0.557, 0.722, 1)
        _SunGlowColor ("Sunlit Rim Glow", Color) = (1.0, 0.965, 0.855, 1)
        _SunDirection ("Sun Direction", Vector) = (0.321, 0.766, -0.557, 0)
        _ScrollA ("Layer A Scroll", Vector) = (0.008, 0.004, 3.2, 0)
        _ScrollB ("Layer B Scroll", Vector) = (-0.005, 0.007, 5.8, 0)
        _Opacity ("Opacity", Range(0, 1)) = 0.86
        _Relief ("Rolling cloud relief", Float) = 0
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
                half4 _SunGlowColor;
                float4 _SunDirection;
                float4 _ScrollA;
                float4 _ScrollB;
                half _Opacity;
                half _Relief;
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
                float3 posWS : TEXCOORD1;
                half4 color : COLOR;
                float fogCoord : TEXCOORD2;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = pos.positionCS;
                output.uv = input.uv;
                output.posWS = pos.positionWS;
                output.color = input.color;
                output.fogCoord = ComputeFogFactor(pos.positionCS.z);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float2 uvA = input.uv * _ScrollA.z + _Time.y * _ScrollA.xy;
                float2 uvB = input.uv * _ScrollB.z + _Time.y * _ScrollB.xy;
                half4 sA = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uvA);
                half4 sB = SAMPLE_TEXTURE2D(_NoiseTex, sampler_NoiseTex, uvB);

                // Mix smooth FBM swells (R) with puffy cellular cloud crests (G) for billowing stylized sea of clouds.
                half swell = saturate(sA.r * 0.58 + sB.r * 0.42);
                half puff = saturate(sA.g * 0.55 + sB.g * 0.45);
                half billow = saturate(swell * 0.54 + puff * 0.46);
                if (_Relief > 0.5)
                {
                    half relief = saturate((input.posWS.y + 21.0) * 0.10);
                    half field = sA.r * 0.42 + sA.b * 0.18 + sB.r * 0.22 + relief * 0.18;
                    billow = smoothstep(0.29, 0.71, field) * 0.70 + 0.18 + (sB.g - 0.5) * 0.08;
                }

                // Soft painterly 3-tone shading with crisp puffy crests
                half3 col = lerp(_TroughColor.rgb, _MidColor.rgb, smoothstep(0.16, 0.52, billow));
                col = lerp(col, _CrestColor.rgb, smoothstep(0.48, 0.84, billow));

                // Subtle warm sunlight sheen facing sun azimuth across cloud crests
                float3 radialDir = normalize(float3(input.posWS.x, 0.001, input.posWS.z));
                float3 sunHoriz = normalize(float3(_SunDirection.x, 0.001, _SunDirection.z));
                float sunRim = saturate(dot(radialDir, sunHoriz) * 0.5 + 0.5);
                float crestMask = smoothstep(0.56, 0.90, billow);
                col = lerp(col, _SunGlowColor.rgb, crestMask * sunRim * 0.34);
                col *= 1.0 + _Relief * (0.18 + crestMask * 0.26);

                // Smooth radial horizon fade driven by vertex color alpha
                half alpha = saturate(input.color.a * lerp(0.76, 1.0, billow) * _Opacity);
                col = MixFog(col, input.fogCoord);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
