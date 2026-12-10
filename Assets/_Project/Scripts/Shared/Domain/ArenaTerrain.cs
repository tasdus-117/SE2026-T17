using System;
using System.Collections.Generic;

namespace SmallArena.Domain
{
    /// <summary>Deterministic 5-island undulating heightfield shared by server and client terrain generation.</summary>
    public static class ArenaTerrain
    {
        public readonly struct IslandRect
        {
            public readonly double MinX;
            public readonly double MaxX;
            public readonly double MinZ;
            public readonly double MaxZ;
            public readonly int SegmentsX;
            public readonly int SegmentsZ;

            public IslandRect(double minX, double maxX, double minZ, double maxZ, int segmentsX, int segmentsZ)
            {
                MinX = minX;
                MaxX = maxX;
                MinZ = minZ;
                MaxZ = maxZ;
                SegmentsX = segmentsX;
                SegmentsZ = segmentsZ;
            }

            public double CenterX => (MinX + MaxX) * 0.5;
            public double CenterZ => (MinZ + MaxZ) * 0.5;
            public double SizeX => MaxX - MinX;
            public double SizeZ => MaxZ - MinZ;

            public bool Contains(double x, double z)
                => x >= MinX && x <= MaxX && z >= MinZ && z <= MaxZ;
        }

        public const double HalfExtent = 8.0;
        public const int GridSegments = 32;
        public const double Amplitude = 0.25;
        public const double WaveFrequency = Math.PI / 4.0;
        // 2.4m jump gap: walk jump clears ~3.46m, sprint jump clears ~6.44m; walking off drops into FallDamage.
        public const double JumpGap = 2.4;
        public const double OuterHalfLength = 5.0;
        public const double OuterDepth = 8.0;
        public const double TotalHalfExtent = HalfExtent + JumpGap + OuterDepth;
        public const double IslandBottomY = -2.2;

        private const double OuterNear = HalfExtent + JumpGap;
        private const double OuterFar = OuterNear + OuterDepth;

        public static readonly IReadOnlyList<IslandRect> Islands = new[]
        {
            new IslandRect(-HalfExtent, HalfExtent, -HalfExtent, HalfExtent, GridSegments, GridSegments),
            new IslandRect(-OuterHalfLength, OuterHalfLength, OuterNear, OuterFar, 20, 16),
            new IslandRect(-OuterHalfLength, OuterHalfLength, -OuterFar, -OuterNear, 20, 16),
            new IslandRect(OuterNear, OuterFar, -OuterHalfLength, OuterHalfLength, 16, 20),
            new IslandRect(-OuterFar, -OuterNear, -OuterHalfLength, OuterHalfLength, 16, 20)
        };

        public static bool ContainsHorizontal(double x, double z)
        {
            for (var i = 0; i < Islands.Count; i++)
                if (Islands[i].Contains(x, z)) return true;
            return false;
        }

        public static double Height(double x, double z)
            => Amplitude * Math.Cos(x * WaveFrequency) * Math.Sin(z * WaveFrequency);

        public static double MinHeight(double minX, double minZ, double maxX, double maxZ)
        {
            const int samples = 4;
            var min = double.PositiveInfinity;
            for (var ix = 0; ix <= samples; ix++)
            {
                var x = minX + (maxX - minX) * ix / samples;
                for (var iz = 0; iz <= samples; iz++)
                {
                    var z = minZ + (maxZ - minZ) * iz / samples;
                    var h = Height(x, z);
                    if (h < min) min = h;
                }
            }
            return min;
        }
    }
}
