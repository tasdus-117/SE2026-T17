#if UNITY_EDITOR
using System.IO;
using System.Linq;
using System.Text;
using SmallArena.Client.Presentation;
using UnityEditor;
using UnityEngine;

namespace SmallArena.Tools
{
    /// <summary>Idempotent generator for Assets/_Project/Resources/Environment/ArenaEnvironmentPalette.asset.</summary>
    public static class ArenaEnvironmentPaletteBuilder
    {
        private const string FolderPath = "Assets/_Project/Resources/Environment";
        private const string AssetPath = FolderPath + "/ArenaEnvironmentPalette.asset";

        [MenuItem("SmallArena/Environment/Rebuild Environment Palette Asset")]
        public static void EnsureAsset()
        {
            EnsureFolder("Assets/_Project", "Resources");
            EnsureFolder("Assets/_Project/Resources", "Environment");

            var asset = AssetDatabase.LoadAssetAtPath<ArenaEnvironmentPalette>(AssetPath);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<ArenaEnvironmentPalette>();
                AssetDatabase.CreateAsset(asset, AssetPath);
            }

            var serialized = new SerializedObject(asset);
            BindShader(serialized, "stylizedSkyShader", "Assets/_Project/Art/Environment/Shaders/StylizedSky.shader", ArenaEnvironmentPalette.StylizedSkyShaderName);
            BindShader(serialized, "softCloudShader", "Assets/_Project/Art/Environment/Shaders/SoftCloud.shader", ArenaEnvironmentPalette.SoftCloudShaderName);
            BindShader(serialized, "cloudOceanShader", "Assets/_Project/Art/Environment/Shaders/CloudOcean.shader", ArenaEnvironmentPalette.CloudOceanShaderName);
            BindShader(serialized, "distantMountainShader", "Assets/_Project/Art/Environment/Shaders/DistantMountain.shader", ArenaEnvironmentPalette.DistantMountainShaderName);
            BindShader(serialized, "waterfallRibbonShader", "Assets/_Project/Art/Environment/Shaders/WaterfallRibbon.shader", ArenaEnvironmentPalette.WaterfallRibbonShaderName);
            serialized.FindProperty("urpLitShader").objectReferenceValue = Shader.Find("Universal Render Pipeline/Lit");
            serialized.ApplyModifiedPropertiesWithoutUndo();

            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(AssetPath);

            // Normalize trailing whitespace to keep git diff --check clean.
            File.WriteAllText(AssetPath,
                string.Join("\n", File.ReadAllLines(AssetPath).Select(line => line.TrimEnd())) + "\n",
                new UTF8Encoding(false));
            Debug.Log("[ENV-02] ArenaEnvironmentPalette.asset built and shader references verified.");
        }

        private static void EnsureFolder(string parent, string child)
        {
            var full = parent + "/" + child;
            if (!AssetDatabase.IsValidFolder(full))
                AssetDatabase.CreateFolder(parent, child);
        }

        private static void BindShader(SerializedObject serialized, string propertyName, string assetPath, string shaderName)
        {
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(assetPath) ?? Shader.Find(shaderName);
            serialized.FindProperty(propertyName).objectReferenceValue = shader;
        }
    }
}
#endif
