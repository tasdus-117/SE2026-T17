using System;
using UnityEngine;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace SmallArena.Client.UI
{
    /// <summary>Prepared on the graphical main thread; each scene view owns and releases its panel/font.</summary>
    internal sealed class AccountPanelResources : IDisposable
    {
        [Serializable] private sealed class DefaultFontBinding { public FontAsset m_DefaultFontAsset; }
        public PanelSettings Settings { get; }
        public FontAsset Font { get; }
        private readonly PanelTextSettings textSettings;
        public AccountPanelResources(int sortingOrder, bool scaleWithScreen = false)
        {
            if (!ClientAccountRuntime.CanCreateAccountView) throw new InvalidOperationException("Account visuals require a graphical client.");
            var theme = Resources.Load<ThemeStyleSheet>("UI/AccountTheme");
            var source = Resources.GetBuiltinResource<UnityEngine.Font>("LegacyRuntime.ttf");
            if (theme == null || source == null) throw new InvalidOperationException("Account UI requires its theme and default font.");
            Font = FontAsset.CreateFontAsset(source.fontNames[0], "Regular");
            if (Font == null) throw new InvalidOperationException("Account UI requires an available system font.");
            Font.TryAddCharacters("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789 .,!?-_/():", out _);
            textSettings = CreateTextSettings(Font);
            Settings = ScriptableObject.CreateInstance<PanelSettings>();
            Settings.themeStyleSheet = theme; Settings.textSettings = textSettings;
            Settings.sortingOrder = sortingOrder;
            if (scaleWithScreen)
            {
                Settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
                Settings.referenceResolution = new Vector2Int(1920, 1080);
                Settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
                Settings.match = 0.5f;
            }
            else
            {
                Settings.scaleMode = PanelScaleMode.ConstantPixelSize;
            }
        }
        private static PanelTextSettings CreateTextSettings(FontAsset font)
        {
            var settings = ScriptableObject.CreateInstance<PanelTextSettings>();
            // Unity 6000.6 ATG reads this serialized default before any text job runs.
            JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(new DefaultFontBinding { m_DefaultFontAsset = font }), settings);
            return settings;
        }
        public void Dispose()
        {
            if (Settings != null) UnityEngine.Object.Destroy(Settings);
            if (textSettings != null) UnityEngine.Object.Destroy(textSettings);
            if (Font != null)
            {
                if (Font.material != null) UnityEngine.Object.Destroy(Font.material);
                if (Font.atlasTextures != null) foreach (var atlas in Font.atlasTextures) if (atlas != null) UnityEngine.Object.Destroy(atlas);
                UnityEngine.Object.Destroy(Font);
            }
        }
    }
}
