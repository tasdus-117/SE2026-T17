#if UNITY_EDITOR
using System;
using System.IO;
using System.Collections;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using NUnit.Framework;

namespace SmallArena.Tests.PlayMode
{
    /// <summary>Uses the real Editor player target, retaining the production CanvasScaler and UITK panel targets.</summary>
    internal sealed class GameViewResolutionScope : IDisposable
    {
        private const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
        private readonly EditorWindow view;
        private readonly object group;
        private readonly Type groupType, viewType;
        private readonly int previousIndex, customIndex;

        public GameViewResolutionScope(int width, int height)
        {
            var assembly = typeof(EditorWindow).Assembly;
            viewType = assembly.GetType("UnityEditor.GameView", true);
            view = EditorWindow.GetWindow(viewType);
            previousIndex = (int)viewType.GetProperty("selectedSizeIndex", Flags).GetValue(view);
            var sizesType = assembly.GetType("UnityEditor.GameViewSizes", true);
            var singleton = typeof(ScriptableSingleton<>).MakeGenericType(sizesType).GetProperty("instance", Flags).GetValue(null);
            var groupId = viewType.GetProperty("currentSizeGroupType", Flags).GetValue(view);
            group = sizesType.GetMethod("GetGroup", Flags).Invoke(singleton, new[] { groupId });
            groupType = group.GetType();
            var builtins = (int)groupType.GetMethod("GetBuiltinCount", Flags).Invoke(group, null);
            customIndex = builtins + (int)groupType.GetMethod("GetCustomCount", Flags).Invoke(group, null);
            var kind = Enum.Parse(assembly.GetType("UnityEditor.GameViewSizeType", true), "FixedResolution");
            var size = Activator.CreateInstance(assembly.GetType("UnityEditor.GameViewSize", true), Flags, null,
                new object[] { kind, width, height, "UI acceptance " + width + "x" + height }, null);
            groupType.GetMethod("AddCustomSize", Flags).Invoke(group, new[] { size });
            viewType.GetProperty("selectedSizeIndex", Flags).SetValue(view, customIndex);
            view.Focus(); view.Repaint();
        }

        public void Capture(string path)
        {
            var target = (RenderTexture)viewType.BaseType.GetField("m_TargetTexture", Flags).GetValue(view);
            if (target == null || target.width != Screen.width || target.height != Screen.height)
                throw new InvalidOperationException("Game View has not rendered the requested player resolution.");
            var previous = RenderTexture.active;
            var pixels = new Texture2D(target.width, target.height, TextureFormat.RGB24, false);
            try
            {
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0); pixels.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var colors = pixels.GetPixels32();
                if (SystemInfo.graphicsUVStartsAtTop)
                    for (var y = 0; y < target.height / 2; y++)
                        for (var x = 0; x < target.width; x++)
                        {
                            var a = y * target.width + x; var b = (target.height - 1 - y) * target.width + x;
                            var color = colors[a]; colors[a] = colors[b]; colors[b] = color;
                        }
                UiTestPng.WritePng(path, target.width, target.height, colors);
            }
            finally { RenderTexture.active = previous; UnityEngine.Object.Destroy(pixels); }
        }

        public static IEnumerator Ready(int width, int height)
        {
            var deadline = Time.realtimeSinceStartup + 8f;
            while ((Screen.width != width || Screen.height != height) && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(Screen.width, Is.EqualTo(width)); Assert.That(Screen.height, Is.EqualTo(height));
            yield return null; yield return null;
            Canvas.ForceUpdateCanvases();
            TestContext.WriteLine($"Actual Game View: {Screen.width}x{Screen.height}");
        }

        public static void AssertCanvas(Canvas canvas, int width, int height)
        {
            Assert.That(Screen.width, Is.EqualTo(width)); Assert.That(Screen.height, Is.EqualTo(height));
            Assert.That(canvas.renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            var scaler = canvas.GetComponent<CanvasScaler>();
            Assert.That(scaler.uiScaleMode, Is.EqualTo(CanvasScaler.ScaleMode.ScaleWithScreenSize));
            var expected = Mathf.Pow(2, Mathf.Lerp(Mathf.Log(width / scaler.referenceResolution.x, 2),
                Mathf.Log(height / scaler.referenceResolution.y, 2), scaler.matchWidthOrHeight));
            Assert.That(canvas.scaleFactor, Is.EqualTo(expected).Within(.001f));
        }

        public static void AssertControl(Selectable control, int width, int height)
        {
            Assert.That(control.gameObject.activeInHierarchy, Is.True, control.name + " must be active in the state under test.");
            var corners = new Vector3[4]; ((RectTransform)control.transform).GetWorldCorners(corners);
            var min = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
            var max = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
            Assert.That(min.x, Is.GreaterThanOrEqualTo(-1), control.name); Assert.That(min.y, Is.GreaterThanOrEqualTo(-1), control.name);
            Assert.That(max.x, Is.LessThanOrEqualTo(width + 1), control.name); Assert.That(max.y, Is.LessThanOrEqualTo(height + 1), control.name);
            Assert.That(max.y - min.y, Is.GreaterThan(0), control.name);
        }

        public void Dispose()
        {
            viewType.GetProperty("selectedSizeIndex", Flags).SetValue(view, previousIndex);
            groupType.GetMethod("RemoveCustomSize", Flags).Invoke(group, new object[] { customIndex });
            view.Repaint();
        }
    }
}
#endif
