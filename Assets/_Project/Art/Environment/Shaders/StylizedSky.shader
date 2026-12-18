Shader "SmallArena/Environment/StylizedSky"
{
    Properties
    {
        _ZenithColor ("Zenith Color", Color) = (0.118, 0.486, 0.961, 1)
        _MidSkyColor ("Mid Sky Color", Color) = (0.412, 0.800, 0.976, 1)
        _HorizonColor ("Horizon Color", Color) = (0.902, 0.965, 1.0, 1)
        _WarmScatterColor ("Warm Solar Scatter", Color) = (1.0, 0.941, 0.761, 1)
        _VoidHazeColor ("Void Haze Color", Color) = (0.796, 0.906, 0.973, 1)
        _VoidMidColor ("Void Mid Color", Color) = (0.231, 0.325, 0.471, 1)
        _VoidDeepColor ("Void Deep Color", Color) = (0.114, 0.153, 0.302, 1)
        _SunColor ("Sun Color", Color) = (1.0, 0.980, 0.914, 1)
        _CloudWispColor ("Sky Cloud Wisp Color", Color) = (0.996, 0.992, 0.965, 1)
        _SunDirection ("Sun Direction", Vector) = (0.321, 0.766, -0.557, 0)
        _SunSize ("Sun Disc Size", Range(0.01, 0.15)) = 0.046
        _SunHaloSize ("Sun Aureole Size", Range(0.08, 0.65)) = 0.34
        _SunIntensity ("Sun Intensity", Range(0.5, 1.05)) = 1.03
        _CloudWispOpacity ("Sky Cloud Wisp Opacity", Range(0, 0.4)) = 0.22
        _CloudWispSpeed ("Sky Cloud Wisp Speed", Float) = 0.014
        _MidHeight ("Height of blue sky", Float) = 0.26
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
                half4 _CloudWispColor;
                float4 _SunDirection;
                half _SunSize;
                half _SunHaloSize;
                half _SunIntensity;
                half _CloudWispOpacity;
                float _CloudWispSpeed;
                float _MidHeight;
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

            float SkyHash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float SkyValueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = SkyHash21(i);
                float b = SkyHash21(i + float2(1.0, 0.0));
                float c = SkyHash21(i + float2(0.0, 1.0));
                float d = SkyHash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            float SkyCloudFbm(float2 p)
            {
                float v = 0.0;
                v += 0.56 * SkyValueNoise(p);
                v += 0.29 * SkyValueNoise(p * 2.07 + float2(3.1, 1.7));
                v += 0.15 * SkyValueNoise(p * 4.13 + float2(-2.4, 5.3));
                return v;
            }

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
                    // Vibrant 3-stop stylized daylight sky gradient
                    float tMid = smoothstep(0.0, _MidHeight, y);
                    float tZenith = smoothstep(0.16, 0.84, y);
                    col = lerp(_HorizonColor.rgb, _MidSkyColor.rgb, tMid);
                    col = lerp(col, _ZenithColor.rgb, tZenith);

                    // Warm sunlit atmospheric horizon glow toward sun azimuth
                    float horizonWeight = exp(-y * 4.4);
                    float scatter = pow(sunDot, 2.2) * horizonWeight * 0.52;
                    float ambientWarmth = horizonWeight * 0.12;
                    col = lerp(col, _WarmScatterColor.rgb, saturate(scatter + ambientWarmth));

                    // Gentle drifting painted sky wisps (projected onto high-altitude plane, calm & non-distracting)
                    float planeMask = smoothstep(0.05, 0.24, y) * (1.0 - smoothstep(0.68, 0.96, y));
                    float2 skyUV = dir.xz / max(y + 0.28, 0.28);
                    float2 driftA = float2(_Time.y * _CloudWispSpeed, _Time.y * _CloudWispSpeed * 0.45);
                    float2 driftB = float2(-_Time.y * _CloudWispSpeed * 0.65, _Time.y * _CloudWispSpeed * 0.35);
                    float wispA = SkyCloudFbm(skyUV * 1.15 + driftA);
                    float wispB = SkyCloudFbm(skyUV * 2.10 + driftB + float2(4.2, -1.8));
                    float wispShape = smoothstep(0.49, 0.78, wispA * 0.65 + wispB * 0.35);
                    // Distant sunlit horizon cloud bank silhouette
                    float horizonBand = smoothstep(0.01, 0.11, y) * (1.0 - smoothstep(0.11, 0.23, y));
                    float bandNoise = smoothstep(0.42, 0.72, SkyCloudFbm(float2(atan2(dir.z, dir.x) * 2.6 + _Time.y * 0.008, y * 10.0)));
                    half3 wispTint = lerp(_CloudWispColor.rgb, _WarmScatterColor.rgb, pow(sunDot, 2.0) * 0.45);
                    float wispAlpha = saturate(wispShape * planeMask * _CloudWispOpacity + bandNoise * horizonBand * 0.18);
                    col = lerp(col, wispTint, wispAlpha);
                }
                else
                {
                    float d = saturate(-y);
                    float tMid = smoothstep(0.0, 0.28, d);
                    float tDeep = smoothstep(0.24, 0.80, d);
                    col = lerp(_VoidHazeColor.rgb, _VoidMidColor.rgb, tMid);
                    col = lerp(col, _VoidDeepColor.rgb, tDeep);
                }

                // Seamless soft horizon mist seam
                float seam = 1.0 - smoothstep(0.0, 0.065, abs(y));
                col = lerp(col, lerp(_VoidHazeColor.rgb, _WarmScatterColor.rgb, pow(sunDot, 2.5) * 0.35), seam * 0.30);

                // Crisp stylized sun disc + warm inner corona + wide soft aureole
                float sunAngle = acos(clamp(dot(dir, sunDir), -1.0, 1.0));
                float disc = 1.0 - smoothstep(_SunSize * 0.74, _SunSize, sunAngle);
                float innerCorona = pow(saturate(1.0 - sunAngle / max(_SunSize * 2.8, 0.01)), 2.2) * 0.36;
                float aureole = pow(saturate(1.0 - sunAngle / max(_SunHaloSize, 0.001)), 2.5) * 0.34;
                float aboveHorizon = smoothstep(-0.04, 0.08, y);
                col = saturate(col + _WarmScatterColor.rgb * (aureole + innerCorona) * aboveHorizon);
                col = lerp(col, _SunColor.rgb * _SunIntensity, disc * aboveHorizon);

                return half4(col, 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
