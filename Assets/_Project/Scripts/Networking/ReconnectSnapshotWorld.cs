using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using SmallArena.Protocol;

namespace SmallArena.Networking
{
    public static class ReconnectSnapshotWorld
    {
        public static BaselineObstacle[] Capture(IReadOnlyList<ArenaObstacle> layout)
        {
            var result = new BaselineObstacle[layout.Count];
            for (var i = 0; i < layout.Count; i++)
            {
                var item = layout[i]; result[i] = new BaselineObstacle { Shape = (int)item.Shape, X = item.Position.x, Y = item.Position.y, Z = item.Position.z,
                    SizeX = item.Size.x, SizeY = item.Size.y, SizeZ = item.Size.z };
            }
            return result;
        }
        public static string Hash(IReadOnlyList<ArenaObstacle> layout)
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            using (var sha = SHA256.Create())
            {
                writer.Write(layout.Count);
                foreach (var item in layout)
                { writer.Write((int)item.Shape); writer.Write(item.Position.x); writer.Write(item.Position.y); writer.Write(item.Position.z); writer.Write(item.Size.x); writer.Write(item.Size.y); writer.Write(item.Size.z); }
                return Convert.ToBase64String(sha.ComputeHash(stream.ToArray()));
            }
        }
    }
}
