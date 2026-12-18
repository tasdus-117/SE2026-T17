using System;
using System.Collections.Generic;

namespace SmallArena.Domain
{
    public enum IslandReliefKind
    {
        UndulatingMeadow,
        TwinHills,
        CraterBowl,
        DiagonalRidge,
        SteppedPlateau
    }

    /// <summary>Deterministic 5-island organic multi-relief heightfield shared by server and client terrain generation.</summary>
    public static class ArenaTerrain
    {
        public sealed class IslandShape
        {
            private readonly double baseR;
            private readonly double a1, p1;
            private readonly double a2, p2;
            private readonly double a3, p3;
            private readonly double a4, p4;
            private readonly double a5, p5;

            public double CenterX { get; }
            public double CenterZ { get; }
            public double MinX { get; }
            public double MaxX { get; }
            public double MinZ { get; }
            public double MaxZ { get; }
            public double SizeX => MaxX - MinX;
            public double SizeZ => MaxZ - MinZ;
            public int RadialRings { get; }
            public int AngularSegments { get; }
            private readonly double horizontalScale;
            public IslandReliefKind Relief { get; }
            public double MinHeight { get; private set; }
            public double MaxHeight { get; private set; }

            internal IslandShape(double centerX, double centerZ, int radialRings, int angularSegments, IslandReliefKind relief,
                double baseR, double a1, double p1, double a2, double p2, double a3, double p3, double a4, double p4, double a5, double p5, double horizontalScale = 1.0)
            {
                CenterX = centerX;
                CenterZ = centerZ;
                RadialRings = radialRings;
                AngularSegments = angularSegments;
                Relief = relief;
                this.baseR = baseR;
                this.horizontalScale = horizontalScale;
                this.a1 = a1; this.p1 = p1;
                this.a2 = a2; this.p2 = p2;
                this.a3 = a3; this.p3 = p3;
                this.a4 = a4; this.p4 = p4;
                this.a5 = a5; this.p5 = p5;

                var minX = double.PositiveInfinity;
                var maxX = double.NegativeInfinity;
                var minZ = double.PositiveInfinity;
                var maxZ = double.NegativeInfinity;
                for (var s = 0; s < angularSegments; s++)
                {
                    var theta = s * 2.0 * Math.PI / angularSegments;
                    var r = RadiusAt(theta);
                    var x = centerX + r * Math.Cos(theta);
                    var z = centerZ + r * Math.Sin(theta);
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (z < minZ) minZ = z;
                    if (z > maxZ) maxZ = z;
                }
                MinX = minX; MaxX = maxX; MinZ = minZ; MaxZ = maxZ;
            }

            internal void MeasureMeshHeights()
            {
                MinHeight = MaxHeight = HeightAt(CenterX, CenterZ);
                for (int ring = 1; ring <= RadialRings; ring++)
                    for (int s = 0; s < AngularSegments; s++)
                    {
                        var theta = s * Math.PI * 2 / AngularSegments;
                        var r = RadiusAt(theta) * ring / RadialRings;
                        var height = HeightAt(CenterX + r * Math.Cos(theta), CenterZ + r * Math.Sin(theta));
                        MinHeight = Math.Min(MinHeight, height);
                        MaxHeight = Math.Max(MaxHeight, height);
                    }
            }

            public double RadiusAt(double angle)
                => horizontalScale * (baseR
                    + a1 * Math.Cos(angle + p1)
                    + a2 * Math.Cos(2.0 * angle + p2)
                    + a3 * Math.Cos(3.0 * angle + p3)
                    + a4 * Math.Cos(4.0 * angle + p4)
                    + a5 * Math.Cos(5.0 * angle + p5));

            public bool Contains(double x, double z, double margin = 0.0)
            {
                var dx = x - CenterX;
                var dz = z - CenterZ;
                var limit = RadiusAt(Math.Atan2(dz, dx)) - margin;
                return limit > 0.0 && (dx * dx + dz * dz) <= limit * limit;
            }

            public bool ContainsFootprint(double minX, double minZ, double maxX, double maxZ, double margin)
            {
                var cx = (minX + maxX) * 0.5;
                var cz = (minZ + maxZ) * 0.5;
                return Contains(cx, cz, margin)
                    && Contains(minX, minZ, margin) && Contains(maxX, minZ, margin)
                    && Contains(minX, maxZ, margin) && Contains(maxX, maxZ, margin)
                    && Contains(cx, minZ, margin) && Contains(cx, maxZ, margin)
                    && Contains(minX, cz, margin) && Contains(maxX, cz, margin);
            }

            public double NormalizedRadius(double x, double z)
            {
                var dx = x - CenterX;
                var dz = z - CenterZ;
                var r = Math.Sqrt(dx * dx + dz * dz);
                var limit = RadiusAt(Math.Atan2(dz, dx));
                return limit > 1e-6 ? r / limit : double.PositiveInfinity;
            }

            public double HeightAt(double x, double z)
            {
                var lx = x - CenterX;
                var lz = z - CenterZ;
                switch (Relief)
                {
                    case IslandReliefKind.UndulatingMeadow:
                    {
                        // Level footing within radius 0.65m of authored spawns prevents initial CharacterController slide.
                        var h = Amplitude * Math.Cos(x * WaveFrequency) * Math.Sin(z * WaveFrequency);
                        var transition = Math.Max(0.0, Math.Min(1.0, (Math.Sqrt(lx * lx + lz * lz) - 6.0) / 2.0));
                        var combatWeight = horizontalScale == 1.0 ? 1.0 : transition * transition * (3.0 - 2.0 * transition);
                        return h * SpawnPadWeight(x, z) * combatWeight;
                    }

                    case IslandReliefKind.TwinHills:
                    {
                        var d1 = (lx + 4.2) * (lx + 4.2) + (lz - 0.5) * (lz - 0.5);
                        var d2 = (lx - 4.2) * (lx - 4.2) + (lz + 0.5) * (lz + 0.5);
                        return 0.85 * Math.Exp(-d1 / (2.0 * 3.4 * 3.4))
                            + 0.78 * Math.Exp(-d2 / (2.0 * 3.4 * 3.4)) - 0.12;
                    }

                    case IslandReliefKind.CraterBowl:
                    {
                        var r = Math.Sqrt(lx * lx + lz * lz);
                        var rim = 0.42 * Math.Exp(-Math.Pow(r - 4.6, 2.0) / (2.0 * 2.0 * 2.0));
                        var pit = 0.52 * Math.Exp(-(r * r) / (2.0 * 2.6 * 2.6));
                        return rim - pit;
                    }

                    case IslandReliefKind.DiagonalRidge:
                    {
                        const double cosA = 0.8191520442889918; // cos(35 deg)
                        const double sinA = 0.573576436351046;  // sin(35 deg)
                        var u = lx * cosA + lz * sinA;
                        var v = -lx * sinA + lz * cosA;
                        return 0.82 * Math.Exp(-(v * v) / (2.0 * 3.2 * 3.2)) * (0.85 + 0.15 * Math.Cos(u * 0.35)) - 0.22;
                    }

                    case IslandReliefKind.SteppedPlateau:
                    {
                        var r = Math.Sqrt(lx * lx + lz * lz);
                        var t = (r - 3.0) / 4.2;
                        if (t < 0.0) t = 0.0;
                        else if (t > 1.0) t = 1.0;
                        var smooth = t * t * (3.0 - 2.0 * t);
                        return 0.72 * (1.0 - smooth) - 0.08 + 0.05 * Math.Sin(lx * 0.4) * Math.Cos(lz * 0.4);
                    }

                    default:
                        return 0.0;
                }
            }
        }

        public readonly struct Point2D
        {
            public readonly double X;
            public readonly double Z;
            public Point2D(double x, double z) { X = x; Z = z; }
        }

        private static readonly Point2D[] SpawnPads =
        {
            new Point2D(0.0, -4.0), new Point2D(0.0, 4.0), new Point2D(-3.0, 0.0),
            new Point2D(-6.0, -6.0), new Point2D(6.0, -6.0), new Point2D(-6.0, 6.0), new Point2D(6.0, 6.0)
        };

        private static double SpawnPadWeight(double x, double z)
        {
            var weight = 1.0;
            for (var i = 0; i < SpawnPads.Length; i++)
            {
                var dx = x - SpawnPads[i].X;
                var dz = z - SpawnPads[i].Z;
                var d2 = dx * dx + dz * dz;
                if (d2 >= 1.9 * 1.9) continue;
                if (d2 <= 0.75 * 0.75) return 0.0;
                var t = (Math.Sqrt(d2) - 0.75) / (1.9 - 0.75);
                var w = t * t * (3.0 - 2.0 * t);
                if (w < weight) weight = w;
            }
            return weight;
        }

        public const double HalfExtent = 8.0;
        public const double Amplitude = 0.25;
        public const double WaveFrequency = Math.PI / 4.0;
        // 10.0m non-jumpable gap: exceeds max sprint-jump (~6.44m) so islands stay visible yet uncrossable; falling kills via FallDamage.
        public const double JumpGap = 10.0;
        public const double IslandBottomY = -2.2;

        public static readonly IReadOnlyList<IslandShape> Islands;
        public static readonly IReadOnlyList<Point2D> GapMidpoints;
        public static readonly double BoundsMinX;
        public static readonly double BoundsMaxX;
        public static readonly double BoundsMinZ;
        public static readonly double BoundsMaxZ;
        public static readonly double TotalHalfExtent;
        public static readonly double MaxSurfaceY;
        public static readonly double MinSurfaceY;

        public static readonly IslandShape BaselineMeadow = CreateMeadow(1.0);
        public const double MeadowScale = 1.13;

        private static IslandShape CreateMeadow(double scale) => new IslandShape(0, 0, 16, 64, IslandReliefKind.UndulatingMeadow,
            11.2, 0, 0, 0.40, 0.35, 0.45, 0.85, 1.05, Math.PI, 0, 0, scale);

        static ArenaTerrain()
        {
            var center = BaselineMeadow;
            // Place each expanded satellite island along N/S/E/W so true minimum boundary gap equals JumpGap (10.0m).
            var north = PlaceSatellite(center, 0.0, 1.0, 16, 64, IslandReliefKind.TwinHills,
                baseR: 10.4, a1: 0.50, p1: 0.30, a2: 1.95, p2: 0.0, a3: 0.70, p3: -1.1, a4: 0.40, p4: 0.5, a5: 0.0, p5: 0.0, out _);
            var south = PlaceSatellite(center, 0.0, -1.0, 16, 64, IslandReliefKind.CraterBowl,
                baseR: 10.2, a1: 1.00, p1: Math.PI * 0.5, a2: 1.80, p2: 0.15, a3: 1.20, p3: -Math.PI * 0.5, a4: 0.0, p4: 0.0, a5: 0.0, p5: 0.0, out _);
            var east = PlaceSatellite(center, 1.0, 0.0, 16, 64, IslandReliefKind.DiagonalRidge,
                baseR: 10.4, a1: 0.45, p1: -0.4, a2: 1.00, p2: Math.PI * 0.5, a3: 1.85, p3: 0.35, a4: 0.45, p4: 1.1, a5: 0.0, p5: 0.0, out _);
            var west = PlaceSatellite(center, -1.0, 0.0, 16, 64, IslandReliefKind.SteppedPlateau,
                baseR: 10.4, a1: 0.95, p1: Math.PI, a2: 1.10, p2: 1.1, a3: 0.85, p3: 2.1, a4: 0.0, p4: 0.0, a5: 0.75, p5: 0.4, out _);

            Islands = new[] { CreateMeadow(MeadowScale), north, south, east, west };
            var gaps = new Point2D[4];
            for (int i = 0; i < gaps.Length; i++)
            {
                MinimumBoundaryDistance(Islands[0], Islands[i + 1], out var a, out var b);
                gaps[i] = new Point2D((a.X + b.X) * 0.5, (a.Z + b.Z) * 0.5);
            }
            GapMidpoints = gaps;

            var minX = double.PositiveInfinity;
            var maxX = double.NegativeInfinity;
            var minZ = double.PositiveInfinity;
            var maxZ = double.NegativeInfinity;
            var minY = double.PositiveInfinity;
            var maxY = double.NegativeInfinity;

            for (var i = 0; i < Islands.Count; i++)
            {
                var island = Islands[i];
                if (island.MinX < minX) minX = island.MinX;
                if (island.MaxX > maxX) maxX = island.MaxX;
                if (island.MinZ < minZ) minZ = island.MinZ;
                if (island.MaxZ > maxZ) maxZ = island.MaxZ;

                island.MeasureMeshHeights();
                minY = Math.Min(minY, island.MinHeight);
                maxY = Math.Max(maxY, island.MaxHeight);
            }

            BoundsMinX = minX; BoundsMaxX = maxX;
            BoundsMinZ = minZ; BoundsMaxZ = maxZ;
            TotalHalfExtent = Math.Max(Math.Max(Math.Abs(minX), Math.Abs(maxX)), Math.Max(Math.Abs(minZ), Math.Abs(maxZ)));
            MinSurfaceY = minY;
            MaxSurfaceY = maxY;
        }

        private static IslandShape PlaceSatellite(IslandShape center, double dirX, double dirZ,
            int rings, int segments, IslandReliefKind relief,
            double baseR, double a1, double p1, double a2, double p2, double a3, double p3, double a4, double p4, double a5, double p5,
            out Point2D gapMidpoint)
        {
            var lo = 18.0;
            var hi = 64.0;
            IslandShape best = null;
            gapMidpoint = default;
            for (var iter = 0; iter < 32; iter++)
            {
                var mid = (lo + hi) * 0.5;
                var candidate = new IslandShape(dirX * mid, dirZ * mid, rings, segments, relief, baseR, a1, p1, a2, p2, a3, p3, a4, p4, a5, p5);
                var dist = MinimumBoundaryDistance(center, candidate, out var ptA, out var ptB);
                best = candidate;
                gapMidpoint = new Point2D((ptA.X + ptB.X) * 0.5, (ptA.Z + ptB.Z) * 0.5);
                if (dist < JumpGap) lo = mid;
                else hi = mid;
            }
            return best;
        }

        public static double MinimumBoundaryDistance(IslandShape a, IslandShape b)
            => MinimumBoundaryDistance(a, b, out _, out _);

        public static double MinimumBoundaryDistance(IslandShape a, IslandShape b, out Point2D closestA, out Point2D closestB)
        {
            const int samples = 128;
            var minDistSq = double.PositiveInfinity;
            closestA = default;
            closestB = default;
            var bx = new double[samples];
            var bz = new double[samples];
            for (var j = 0; j < samples; j++)
            {
                var tb = j * 2.0 * Math.PI / samples;
                var rb = b.RadiusAt(tb);
                bx[j] = b.CenterX + rb * Math.Cos(tb);
                bz[j] = b.CenterZ + rb * Math.Sin(tb);
            }
            for (var i = 0; i < samples; i++)
            {
                var ta = i * 2.0 * Math.PI / samples;
                var ra = a.RadiusAt(ta);
                var ax = a.CenterX + ra * Math.Cos(ta);
                var az = a.CenterZ + ra * Math.Sin(ta);
                if (b.Contains(ax, az))
                {
                    closestA = closestB = new Point2D(ax, az);
                    return 0.0;
                }
                for (var j = 0; j < samples; j++)
                {
                    var dx = ax - bx[j];
                    var dz = az - bz[j];
                    var d2 = dx * dx + dz * dz;
                    if (d2 < minDistSq)
                    {
                        minDistSq = d2;
                        closestA = new Point2D(ax, az);
                        closestB = new Point2D(bx[j], bz[j]);
                    }
                }
            }
            return Math.Sqrt(minDistSq);
        }

        // Minimum distance between the actual polygonal edges that the mesh builder emits.
        public static double MinimumMeshBoundaryDistance(IslandShape a, IslandShape b)
        {
            Point2D[] Loop(IslandShape island)
            {
                var points = new Point2D[island.AngularSegments];
                for (int i = 0; i < points.Length; i++)
                {
                    var angle = i * 2 * Math.PI / points.Length;
                    var r = island.RadiusAt(angle);
                    points[i] = new Point2D(island.CenterX + r * Math.Cos(angle), island.CenterZ + r * Math.Sin(angle));
                }
                return points;
            }
            double ToSegment(Point2D p, Point2D start, Point2D end)
            {
                double x = end.X - start.X, z = end.Z - start.Z;
                double dot = ((p.X - start.X) * x + (p.Z - start.Z) * z) / (x * x + z * z);
                double t = Math.Max(0, Math.Min(1, dot));
                double dx = p.X - start.X - x * t, dz = p.Z - start.Z - z * t;
                return dx * dx + dz * dz;
            }
            double Side(Point2D from, Point2D to, Point2D point)
                => (to.X - from.X) * (point.Z - from.Z) - (to.Z - from.Z) * (point.X - from.X);

            var first = Loop(a);
            var second = Loop(b);
            foreach (var p in first) if (b.Contains(p.X, p.Z)) return 0;
            foreach (var q in second) if (a.Contains(q.X, q.Z)) return 0;
            double distance = double.PositiveInfinity;
            for (int i = 0; i < first.Length; i++)
            for (int j = 0; j < second.Length; j++)
            {
                var p = first[i];
                var q = second[j];
                var pNext = first[(i + 1) % first.Length];
                var qNext = second[(j + 1) % second.Length];
                if (Side(p, pNext, q) * Side(p, pNext, qNext) < 0 &&
                    Side(q, qNext, p) * Side(q, qNext, pNext) < 0) return 0;
                distance = Math.Min(distance, ToSegment(p, q, qNext));
                distance = Math.Min(distance, ToSegment(q, p, pNext));
            }
            return Math.Sqrt(distance);
        }

        public static bool ContainsHorizontal(double x, double z)
        {
            for (var i = 0; i < Islands.Count; i++)
                if (Islands[i].Contains(x, z)) return true;
            return false;
        }

        public static double Height(double x, double z)
        {
            var bestIndex = 0;
            var bestNorm = double.PositiveInfinity;
            for (var i = 0; i < Islands.Count; i++)
            {
                var norm = Islands[i].NormalizedRadius(x, z);
                if (norm <= 1.0) return Islands[i].HeightAt(x, z);
                if (norm < bestNorm) { bestNorm = norm; bestIndex = i; }
            }
            return Islands[bestIndex].HeightAt(x, z);
        }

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
