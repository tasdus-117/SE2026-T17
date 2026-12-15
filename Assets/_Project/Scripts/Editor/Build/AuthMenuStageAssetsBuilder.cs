#if UNITY_EDITOR
using System.IO;
using System.Linq;
using System.Text;
using SmallArena.Client.Presentation;
using UnityEditor;
using UnityEngine;

namespace SmallArena.Tools
{
    /// <summary>Idempotent generator for Assets/_Project/Resources/UI/AuthMenuStageAssets.asset.</summary>
    public static class AuthMenuStageAssetsBuilder
    {
        private const string FolderPath = "Assets/_Project/Resources/UI";
        private const string AssetPath = FolderPath + "/AuthMenuStageAssets.asset";

        [MenuItem("SmallArena/UI/Rebuild AuthMenu Stage Assets")]
        public static void EnsureAsset()
        {
            if (!AssetDatabase.IsValidFolder("Assets/_Project/Resources"))
                AssetDatabase.CreateFolder("Assets/_Project", "Resources");
            if (!AssetDatabase.IsValidFolder(FolderPath))
                AssetDatabase.CreateFolder("Assets/_Project/Resources", "UI");

            var asset = AssetDatabase.LoadAssetAtPath<AuthMenuStageAssets>(AssetPath);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<AuthMenuStageAssets>();
                AssetDatabase.CreateAsset(asset, AssetPath);
            }

            var serialized = new SerializedObject(asset);
            serialized.FindProperty("beanPrefab").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Visuals/Bean.prefab");
            serialized.FindProperty("floorTemplate").objectReferenceValue =
                AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Materials/FloorSlate.mat");

            var slotPaths = new[]
            {
                "Assets/_Project/Art/Bean/Mint.mat",
                "Assets/_Project/Art/Bean/Peach.mat",
                "Assets/_Project/Art/Bean/Lavender.mat",
                "Assets/_Project/Art/Bean/Cream.mat"
            };
            var slots = serialized.FindProperty("beanSlotMaterials");
            slots.arraySize = slotPaths.Length;
            for (var i = 0; i < slotPaths.Length; i++)
                slots.GetArrayElementAtIndex(i).objectReferenceValue = AssetDatabase.LoadAssetAtPath<Material>(slotPaths[i]);

            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(AssetPath);

            File.WriteAllText(AssetPath,
                string.Join("\n", File.ReadAllLines(AssetPath).Select(line => line.TrimEnd())) + "\n",
                new UTF8Encoding(false));
            ConfigureAuthKeyArtImporter();
            Debug.Log("[M6-UI-02-R02] AuthMenuStageAssets.asset and AuthMenuKeyArt import settings verified.");
        }

        public static void ConfigureAuthKeyArtImporter()
        {
            const string keyArtPath = "Assets/_Project/Resources/UI/Backgrounds/AuthMenuKeyArt.png";
            var importer = AssetImporter.GetAtPath(keyArtPath) as TextureImporter;
            if (importer == null)
            {
                Debug.LogWarning("[M6-UI-02-R02] AuthMenuKeyArt.png importer not found at " + keyArtPath);
                return;
            }
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = true;
            importer.isReadable = false;
            importer.mipmapEnabled = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.maxTextureSize = 2048;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
            importer.SaveAndReimport();
        }
    }
}
#endif
