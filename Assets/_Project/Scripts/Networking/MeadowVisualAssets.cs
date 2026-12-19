#if !UNITY_SERVER
using System;
using UnityEngine;

namespace SmallArena.Networking
{
    // Models carry no runtime components; the authoritative obstacle and terrain code owns placement.
    internal static class MeadowVisualAssets
    {
        private const string Root = "Environment/MeadowAI/";

        // The Windows player can also be launched as a dedicated server.
        internal static bool ShouldPresent =>
            !(Mirror.NetworkManager.singleton is ArenaNetworkManager manager) || !manager.IsDedicatedServer;

        internal static Mesh Mesh(string name)
        {
            var model = Resources.Load<GameObject>(Root + name);
            var filter = model != null ? model.GetComponentInChildren<MeshFilter>() : null;
            if (filter == null || filter.sharedMesh == null)
                throw new InvalidOperationException("Missing Meadow model: " + name);
            return filter.sharedMesh;
        }

        internal static Material Material(string name)
        {
            var material = Resources.Load<Material>(Root + name);
            if (material == null) throw new InvalidOperationException("Missing Meadow material: " + name);
            return material;
        }
    }
}
#endif
