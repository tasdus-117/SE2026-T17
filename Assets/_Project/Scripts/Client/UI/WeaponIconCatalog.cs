using System.Collections.Generic;
using SmallArena.Domain;
using SmallArena.Protocol;
using UnityEngine;

namespace SmallArena.Client.UI
{
    /// <summary>Cached static weapon HUD icon lookup derived from actual weapon models + unarmed fist.</summary>
    public static class WeaponIconCatalog
    {
        public const string FistKey = "Weapon_Fist";
        public const string SlipperKey = "Weapon_Slipper";
        public const string BroomKey = "Weapon_Broom";
        public const string FishGunKey = "Weapon_FishGun";

        private static readonly Dictionary<string, Sprite> cache = new Dictionary<string, Sprite>(4);

        public static string KeyFor(bool equipped, WeaponMode mode, WeaponKind kind)
        {
            if (!equipped) return FistKey;
            if (mode == WeaponMode.Ranged) return FishGunKey;
            return kind == WeaponKind.Broom ? BroomKey : SlipperKey;
        }

        public static Sprite For(bool equipped, WeaponMode mode, WeaponKind kind)
            => Load(KeyFor(equipped, mode, kind));

        public static Sprite Load(string key)
        {
#if UNITY_SERVER
            return null;
#else
            if (cache.TryGetValue(key, out var existing) && existing != null) return existing;
            var sprite = Resources.Load<Sprite>("UI/Icons/" + key);
            if (sprite == null)
            {
                var tex = Resources.Load<Texture2D>("UI/Icons/" + key);
                if (tex != null)
                    sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            }
            if (sprite != null) cache[key] = sprite;
            return sprite;
#endif
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetCache() => cache.Clear();
    }
}
