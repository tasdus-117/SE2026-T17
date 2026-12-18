Shader "SmallArena/Environment/SoftCloud"
{
    Properties
    {
        _MainTex ("Cloud Puff Texture", 2D) = "white" {}
        _SunTopColor ("Sun-Facing Top Color", Color) = (1.0, 0.992, 0.961, 1)
        _MidtoneColor ("Sky Midtone Color", Color) = (0.863, 0.922, 0.980, 1)
        _UndersideColor ("Slate Underside Color", Color) = (0.557, 0.659, 0.796, 1)
        _RimGlowColor ("Sun Silver Lining", Color) = (1.0, 0.965, 0.847, 1)
        _SunDirection ("Sun Direction", Vector) = (0.321, 0.766, -0.557, 0)
        _Opacity ("Opacity", Range(0, 1)) = 0.92
        _Bank ("Sculpted bank silhouette", Float) = 0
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
                half4 _RimGlowColor;
                float4 _SunDirection;
                half _Opacity;
                half _Bank;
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
                float3 viewDirWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                half4 color : COLOR;
                float fogCoord : TEXCOORD3;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                VertexPositionInputs pos = GetVertexPositionInputs(input.positionOS.xyz);
                output.positionCS = pos.positionCS;
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.viewDirWS = GetWorldSpaceNormalizeViewDir(pos.positionWS);
                output.uv = TRANSFORM_TEX(input.uv, _MainTex);
                output.color = input.color;
                output.fogCoord = ComputeFogFactor(pos.positionCS.z);
                return output;
            }

            float dome(float x, float center, float width)
            {
                float d = (x - center) / width;
                return sqrt(saturate(1.0 - d * d));
            }

            half4 frag(Varyings input) : SV_Target
            {
                if (_Bank > 0.5)
                {
                    float2 uv = input.uv;
                    half3 shape = input.color.rgb;
                    half3 noise = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, uv * float2(0.66, 0.24) + shape.xy).rgb;
                    float x = uv.x + (noise.b - 0.5) * 0.065;
                    float crest = dome(x, 0.5, 0.47) * 0.26;
                    crest = max(crest, dome(x, 0.28, 0.16) * (0.21 + shape.r * 0.25));
                    crest = max(crest, dome(x, 0.37 + shape.g * 0.25, 0.18) * (0.42 + shape.b * 0.22));
                    crest = max(crest, dome(x, 0.72, 0.17) * (0.49 - shape.r * 0.25));
                    crest = max(crest, dome(x, 0.19 + shape.b * 0.6, 0.11) * (0.35 + shape.g * 0.21));
                    float top = 0.25 + crest + (noise.r - 0.5) * 0.15 + (noise.b - 0.5) * 0.12;
                    float base = 0.25 - dome(x, 0.5, 0.47) * 0.14 + (noise.b - 0.5) * 0.09;
                    float alpha = smoothstep(0.0, 0.08, uv.y - base) * smoothstep(0.0, 0.035, top - uv.y);
                    alpha *= smoothstep(0.0, 0.09, min(x, 1.0 - x));
                    half light = saturate((uv.y - base) / max(0.05, top - base) + (noise.g - 0.5) * 0.13);
                    half3 tint = lerp(_UndersideColor.rgb, _MidtoneColor.rgb, smoothstep(0, 0.44, light));
                    tint = lerp(tint, _SunTopColor.rgb * 1.48, smoothstep(0.36, 0.86, light + (noise.r - 0.5) * 0.32));
                    return half4(MixFog(tint, input.fogCoord), alpha * _Opacity);
                }
                half4 tex = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, input.uv);
                float3 n = normalize(input.normalWS);
                float3 v = normalize(input.viewDirWS);
                float3 sunDir = normalize(_SunDirection.xyz);

                float ndl = saturate(dot(n, sunDir) * 0.5 + 0.5);
                float upBias = saturate(n.y * 0.5 + 0.5);
                float lightFactor = saturate(lerp(upBias, ndl, 0.52) * 0.62 + input.color.r * 0.38);

                // Lush stylized 3-stop painterly cloud ramp
                half3 col = lerp(_UndersideColor.rgb, _MidtoneColor.rgb, smoothstep(0.10, 0.54, lightFactor));
                col = lerp(col, _SunTopColor.rgb, smoothstep(0.46, 0.88, lightFactor));

                // Soft silver-lining rim glow when backlit or glancing toward the sun
                float fresnel = pow(1.0 - saturate(abs(dot(n, v))), 2.2);
                float sunBacklit = pow(saturate(dot(-v, sunDir) * 0.5 + 0.5), 2.5);
                col = lerp(col, _RimGlowColor.rgb, saturate(fresnel * (0.28 + 0.48 * sunBacklit) * lightFactor));
                col = lerp(col, _SunTopColor.rgb, tex.r * 0.14);

                // Gently feather grazing edges for fluffy non-polygonal cumulus silhouette
                float edgeSoft = lerp(0.72, 1.0, saturate(abs(dot(n, v)) * 1.45));
                half alpha = saturate(tex.a * input.color.a * edgeSoft * _Opacity);
                col = MixFog(col, input.fogCoord);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
