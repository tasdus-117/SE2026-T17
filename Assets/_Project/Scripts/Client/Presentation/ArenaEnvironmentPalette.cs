using UnityEngine;

namespace SmallArena.Client.Presentation
{
    /// <summary>Explicitly serializes environment shader references in Resources so Standalone builds never strip variants.</summary>
    public sealed class ArenaEnvironmentPalette : ScriptableObject
    {
        public const string ResourcePath = "Environment/ArenaEnvironmentPalette";

        public const string StylizedSkyShaderName = "SmallArena/Environment/StylizedSky";
        public const string SoftCloudShaderName = "SmallArena/Environment/SoftCloud";
        public const string CloudOceanShaderName = "SmallArena/Environment/CloudOcean";
        public const string DistantMountainShaderName = "SmallArena/Environment/DistantMountain";
        public const string WaterfallRibbonShaderName = "SmallArena/Environment/WaterfallRibbon";

        [SerializeField] private Shader stylizedSkyShader = null;
        [SerializeField] private Shader softCloudShader = null;
        [SerializeField] private Shader cloudOceanShader = null;
        [SerializeField] private Shader distantMountainShader = null;
        [SerializeField] private Shader waterfallRibbonShader = null;
        [SerializeField] private Shader urpLitShader = null;

        public Shader StylizedSkyShader => Resolve(stylizedSkyShader, StylizedSkyShaderName);
        public Shader SoftCloudShader => Resolve(softCloudShader, SoftCloudShaderName);
        public Shader CloudOceanShader => Resolve(cloudOceanShader, CloudOceanShaderName);
        public Shader DistantMountainShader => Resolve(distantMountainShader, DistantMountainShaderName);
        public Shader WaterfallRibbonShader => Resolve(waterfallRibbonShader, WaterfallRibbonShaderName);
        public Shader UrpLitShader => Resolve(urpLitShader, "Universal Render Pipeline/Lit");

        public static ArenaEnvironmentPalette LoadOrNull() => Resources.Load<ArenaEnvironmentPalette>(ResourcePath);

        public static Shader ResolveShader(ArenaEnvironmentPalette palette, Shader explicitRef, string shaderName, string fallbackName = "Universal Render Pipeline/Unlit")
        {
            if (explicitRef != null) return explicitRef;
            return Shader.Find(shaderName) ?? Shader.Find(fallbackName);
        }

        private static Shader Resolve(Shader serialized, string shaderName)
            => serialized != null ? serialized : Shader.Find(shaderName);
    }
}
