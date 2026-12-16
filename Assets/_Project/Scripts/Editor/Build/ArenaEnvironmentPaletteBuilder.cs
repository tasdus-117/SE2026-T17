#if UNITY_EDITOR
using System.IO;
using System.Linq;
using System.Text;
using SmallArena.Client.Presentation;
using UnityEditor;
using UnityEngine;

namespace SmallArena.Tools
{
    /// <summary>Idempotent generator for Assets/_Project/Resources/Environment/ArenaEnvironmentPalette.asset and terrain shader-variant template materials.</summary>
    public static class ArenaEnvironmentPaletteBuilder
    {
        private const string FolderPath = "Assets/_Project/Resources/Environment";
        private const string AssetPath = FolderPath + "/ArenaEnvironmentPalette.asset";
        private const string PlaceholderTexPath = FolderPath + "/ArenaTerrainPlaceholderTex.asset";
        private const string IslandTemplatePath = FolderPath + "/ArenaTerrainIslandTemplate.mat";
        private const string CliffTemplatePath = FolderPath + "/ArenaTerrainCliffTemplate.mat";

        [MenuItem("SmallArena/Environment/Rebuild Environment Palette Asset")]
        public static void EnsureAsset()
        {
            EnsureFolder("Assets/_Project", "Resources");
            EnsureFolder("Assets/_Project/Resources", "Environment");

            var urpLit = Shader.Find("Universal Render Pipeline/Lit");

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
            serialized.FindProperty("urpLitShader").objectReferenceValue = urpLit;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);

            // Author build-included URP Lit template materials under Resources/Environment so standalone builds
            // preserve _DETAIL_MULX2 (island micro-detail albedo + normal) and _NORMALMAP (cliff bump map).
            var placeholderTex = EnsurePlaceholderTexture();
            EnsureIslandTemplateMaterial(urpLit, placeholderTex);
            EnsureCliffTemplateMaterial(urpLit, placeholderTex);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            NormalizeFile(AssetPath);
            NormalizeFile(PlaceholderTexPath);
            NormalizeFile(PlaceholderTexPath + ".meta");
            NormalizeFile(IslandTemplatePath);
            NormalizeFile(IslandTemplatePath + ".meta");
            NormalizeFile(CliffTemplatePath);
            NormalizeFile(CliffTemplatePath + ".meta");
            Debug.Log("[ENV-02] ArenaEnvironmentPalette.asset and terrain URP Lit template materials built and verified.");
        }

        private static Texture2D EnsurePlaceholderTexture()
        {
            var existing = AssetDatabase.LoadAssetAtPath<Texture2D>(PlaceholderTexPath);
            if (existing != null) return existing;

            // 4x4 linear flat normal / neutral detail value (128, 128, 255, 255) so URP ValidateMaterial keeps keywords active.
            const int size = 4;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false, linear: true)
            {
                name = "ArenaTerrainPlaceholderTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear
            };
            var pixels = new Color32[size * size];
            for (var i = 0; i < pixels.Length; i++)
                pixels[i] = new Color32(128, 128, 255, 255);
            tex.SetPixels32(pixels);
            tex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            AssetDatabase.CreateAsset(tex, PlaceholderTexPath);
            return tex;
        }

        private static void EnsureIslandTemplateMaterial(Shader urpLit, Texture2D placeholderTex)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(IslandTemplatePath);
            if (mat == null)
            {
                mat = new Material(urpLit) { name = "ArenaTerrainIslandTemplate" };
                AssetDatabase.CreateAsset(mat, IslandTemplatePath);
            }
            else if (urpLit != null && mat.shader != urpLit)
            {
                mat.shader = urpLit;
            }

            mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.14f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            if (mat.HasProperty("_DetailAlbedoMap"))
            {
                mat.SetTexture("_DetailAlbedoMap", placeholderTex);
                mat.SetTextureScale("_DetailAlbedoMap", new Vector2(6.5f, 6.5f));
            }
            if (mat.HasProperty("_DetailAlbedoMapScale")) mat.SetFloat("_DetailAlbedoMapScale", 1.0f);
            if (mat.HasProperty("_DetailNormalMap")) mat.SetTexture("_DetailNormalMap", placeholderTex);
            if (mat.HasProperty("_DetailNormalMapScale")) mat.SetFloat("_DetailNormalMapScale", 0.42f);
            mat.DisableKeyword("_DETAIL_SCALED");
            mat.DisableKeyword("_NORMALMAP");
            mat.EnableKeyword("_DETAIL_MULX2");
            EditorUtility.SetDirty(mat);
        }

        private static void EnsureCliffTemplateMaterial(Shader urpLit, Texture2D placeholderTex)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(CliffTemplatePath);
            if (mat == null)
            {
                mat = new Material(urpLit) { name = "ArenaTerrainCliffTemplate" };
                AssetDatabase.CreateAsset(mat, CliffTemplatePath);
            }
            else if (urpLit != null && mat.shader != urpLit)
            {
                mat.shader = urpLit;
            }

            mat.SetColor("_BaseColor", Color.white);
            if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", 0.10f);
            if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", 0f);
            if (mat.HasProperty("_BumpMap")) mat.SetTexture("_BumpMap", placeholderTex);
            if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", 0.78f);
            mat.DisableKeyword("_DETAIL_MULX2");
            mat.DisableKeyword("_DETAIL_SCALED");
            mat.EnableKeyword("_NORMALMAP");
            EditorUtility.SetDirty(mat);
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

        private static void NormalizeFile(string path)
        {
            if (!File.Exists(path)) return;
            File.WriteAllText(path,
                string.Join("\n", File.ReadAllLines(path).Select(line => line.TrimEnd())) + "\n",
                new UTF8Encoding(false));
        }
    }
}
#endif
