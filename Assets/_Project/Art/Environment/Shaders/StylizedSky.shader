Shader "SmallArena/Environment/StylizedSky"
{
    Properties
    {
        _ZenithColor ("Zenith Color", Color) = (0.145, 0.388, 0.922, 1)
        _MidSkyColor ("Mid Sky Color", Color) = (0.490, 0.827, 0.988, 1)
        _HorizonColor ("Horizon Color", Color) = (0.878, 0.949, 0.996, 1)
        _WarmScatterColor ("Warm Solar Scatter", Color) = (0.996, 0.953, 0.780, 1)
        _VoidHazeColor ("Void Haze Color", Color) = (0.773, 0.878, 0.941, 1)
        _VoidMidColor ("Void Mid Color", Color) = (0.200, 0.255, 0.333, 1)
        _VoidDeepColor ("Void Deep Color", Color) = (0.090, 0.106, 0.208, 1)
        _SunColor ("Sun Color", Color) = (1.0, 0.969, 0.898, 1)
        _SunDirection ("Sun Direction", Vector) = (0.321, 0.766, -0.557, 0)
        _SunSize ("Sun Disc Size", Range(0.01, 0.15)) = 0.042
        _SunHaloSize ("Sun Aureole Size", Range(0.08, 0.65)) = 0.26
        _SunIntensity ("Sun Intensity", Range(0.5, 1.05)) = 1.02
    }

    SubShader
    {
        Tags
        {
            "Queue" = "Background"
            "RenderType" = "Background"
            "PreviewType" = "Skybox"
            "RenderPipeline" = "UniversalPipeline"
        }
        Cull Off
        ZWrite Off

        Pass
        {
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                half4 _ZenithColor;
                half4 _MidSkyColor;
                half4 _HorizonColor;
                half4 _WarmScatterColor;
                half4 _VoidHazeColor;
                half4 _VoidMidColor;
                half4 _VoidDeepColor;
                half4 _SunColor;
                float4 _SunDirection;
                half _SunSize;
                half _SunHaloSize;
                half _SunIntensity;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 dirWS : TEXCOORD0;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.dirWS = input.positionOS.xyz;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 dir = normalize(input.dirWS);
                float y = dir.y;
                float3 sunDir = normalize(_SunDirection.xyz);
                float sunDot = saturate(dot(dir, sunDir));

                half3 col;
                if (y >= 0.0)
                {
                    float tMid = smoothstep(0.0, 0.24, y);
                    float tZenith = smoothstep(0.18, 0.82, y);
                    col = lerp(_HorizonColor.rgb, _MidSkyColor.rgb, tMid);
                    col = lerp(col, _ZenithColor.rgb, tZenith);

                    // Subtle painterly warm solar scattering along the horizon near sun azimuth
                    float horizonWeight = exp(-y * 5.2);
                    float scatter = pow(sunDot, 2.5) * horizonWeight * 0.42;
                    col = lerp(col, _WarmScatterColor.rgb, scatter);
                }
                else
                {
                    float d = saturate(-y);
                    float tMid = smoothstep(0.0, 0.30, d);
                    float tDeep = smoothstep(0.26, 0.82, d);
                    col = lerp(_VoidHazeColor.rgb, _VoidMidColor.rgb, tMid);
                    col = lerp(col, _VoidDeepColor.rgb, tDeep);
                }

                // Soft horizon seam blend
                float seam = 1.0 - smoothstep(0.0, 0.055, abs(y));
                col = lerp(col, _VoidHazeColor.rgb, seam * 0.25);

                // Soft stylized non-HDR sun disc & atmospheric aureole
                float sunAngle = acos(clamp(dot(dir, sunDir), -1.0, 1.0));
                float disc = 1.0 - smoothstep(_SunSize * 0.68, _SunSize, sunAngle);
                float aureole = pow(saturate(1.0 - sunAngle / max(_SunHaloSize, 0.001)), 2.8) * 0.34;
                float aboveHorizon = smoothstep(-0.04, 0.08, y);
                col = saturate(col + _WarmScatterColor.rgb * aureole * aboveHorizon);
                col = lerp(col, _SunColor.rgb * _SunIntensity, disc * aboveHorizon);

                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
