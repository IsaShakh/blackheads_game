using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using UnityEngine;

namespace Blackheads.Gestures
{
    public sealed class SurfaceHeader
    {
        public readonly string MeshVersion, MasksVersion, ControlPointsVersion, UnityMeshSha256, GeneratorSeed;
        public readonly string[] ZoneIds;
        public readonly int[] MaskIndices;

        public SurfaceHeader(string meshVersion, string masksVersion, string controlPointsVersion,
            string unityMeshSha256, string generatorSeed, string[] zoneIds, int[] maskIndices)
        {
            MeshVersion = meshVersion;
            MasksVersion = masksVersion;
            ControlPointsVersion = controlPointsVersion;
            UnityMeshSha256 = unityMeshSha256;
            GeneratorSeed = generatorSeed;
            ZoneIds = zoneIds;
            MaskIndices = maskIndices;
        }
    }

    // Mip 0, rows from v=0. One bit per cell, least significant bit first.
    public readonly struct CoveragePlane
    {
        public readonly int Width, Height;
        public readonly byte[] Bits;
        public CoveragePlane(int width, int height, byte[] bits) => (Width, Height, Bits) = (width, height, bits);
    }

    // Support.bytes is independent of the v1 binding JSON. Only the verified snapshot reaches the query.
    public sealed class SurfacePackage
    {
        const int Schema = 2, DigestSize = 32;
        internal readonly Mesh Rest;
        internal readonly NoseLayout.Surface Geometry;
        readonly int[] twins;
        readonly byte[] gates;
        readonly CoveragePlane[] maps;
        readonly int[] maskIndices;
        public string SupportHash { get; }

        SurfacePackage(Mesh rest, NoseLayout.Surface geometry, byte[] gates, int[] twins, CoveragePlane[] maps,
            int[] maskIndices, byte[] hash)
        {
            Rest = rest;
            Geometry = geometry;
            this.gates = gates;
            this.twins = twins;
            this.maps = maps;
            this.maskIndices = (int[])maskIndices.Clone();
            SupportHash = BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
        }

        // F1 supplies original half-edge pairs: e=3*triangle+i runs from corner i to (i+1)%3.
        // -1 means boundary. Maps are in maskIndex order, followed by Zones.R and Exclude.
        public static byte[] Encode(SurfaceHeader header, byte[] gates, int[] twins, params CoveragePlane[] maps)
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            writer.Write(Schema);
            writer.Write(header.MeshVersion);
            writer.Write(header.MasksVersion);
            writer.Write(header.ControlPointsVersion);
            writer.Write(header.UnityMeshSha256);
            writer.Write(header.GeneratorSeed ?? "");
            writer.Write(header.ZoneIds.Length);
            for (int i = 0; i < header.ZoneIds.Length; i++)
            {
                writer.Write(header.ZoneIds[i]);
                writer.Write(header.MaskIndices[i]);
            }
            writer.Write(gates.Length);
            writer.Write(gates);
            writer.Write(twins.Length);
            foreach (int twin in twins) writer.Write(twin);
            writer.Write(maps.Length);
            foreach (var plane in maps)
            {
                writer.Write(plane.Width);
                writer.Write(plane.Height);
                writer.Write(plane.Bits.Length);
                writer.Write(plane.Bits);
            }
            using var sha = SHA256.Create();
            writer.Write(sha.ComputeHash(stream.GetBuffer(), 0, (int)stream.Length));
            return stream.ToArray();
        }

        public static SupportResult TryOpen(Mesh rest, SurfaceHeader expected, byte[] data,
            byte[] eligibility, out SurfacePackage package)
        {
            package = null;
            if (!rest || !rest.isReadable || rest.vertexCount == 0 || !rest.HasVertexAttribute(
                UnityEngine.Rendering.VertexAttribute.Normal) ||
                !rest.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0))
                return new SupportResult("mesh");
            for (int i = 0; i < rest.subMeshCount; i++)
                if (rest.GetTopology(i) != MeshTopology.Triangles) return new SupportResult("mesh");
            var geometry = new NoseLayout.Surface(rest);
            if (geometry.FaceCount == 0) return new SupportResult("mesh");
            return TryOpen(rest, geometry, expected, data, eligibility, out package);
        }

        internal static SupportResult TryOpen(Mesh rest, NoseLayout.Surface geometry, SurfaceHeader expected,
            byte[] data, byte[] eligibility, out SurfacePackage package)
        {
            package = null;
            int n = geometry.FaceCount;
            if (eligibility == null || eligibility.Length != 2 * n) return new SupportResult("eligibility-size");
            if (data == null || data.Length <= DigestSize) return new SupportResult("support-size");
            int length = data.Length - DigestSize;
            using var sha = SHA256.Create();
            byte[] digest = sha.ComputeHash(data, 0, length);
            if (!data.AsSpan(length).SequenceEqual(digest)) return new SupportResult("support-hash");
            using var stream = new MemoryStream(data, 0, length, false);
            using var reader = new BinaryReader(stream);
            try
            {
                if (reader.ReadInt32() != Schema) return new SupportResult("schema");
                if (expected == null || string.IsNullOrWhiteSpace(expected.MeshVersion) ||
                    string.IsNullOrWhiteSpace(expected.MasksVersion) || string.IsNullOrWhiteSpace(expected.ControlPointsVersion) ||
                    reader.ReadString() != expected.MeshVersion || reader.ReadString() != expected.MasksVersion ||
                    reader.ReadString() != expected.ControlPointsVersion) return new SupportResult("version");
                if (reader.ReadString() != expected.UnityMeshSha256 ||
                    !string.Equals(geometry.Fingerprint(), expected.UnityMeshSha256, StringComparison.OrdinalIgnoreCase))
                    return new SupportResult("fingerprint");
                if (reader.ReadString() != (expected.GeneratorSeed ?? "")) return new SupportResult("version");

                int count = reader.ReadInt32();
                if (count < 1 || count > byte.MaxValue || expected.ZoneIds?.Length != count ||
                    expected.MaskIndices?.Length != count) return new SupportResult("zone-table");
                var ids = new HashSet<string>(StringComparer.Ordinal);
                var indices = new HashSet<int>();
                for (int i = 0; i < count; i++)
                {
                    string id = reader.ReadString();
                    int mask = reader.ReadInt32();
                    if (string.IsNullOrWhiteSpace(id) || !ids.Add(id) || id != expected.ZoneIds[i] ||
                        mask < 0 || mask >= count || !indices.Add(mask) || mask != expected.MaskIndices[i])
                        return new SupportResult("zone-table");
                }

                if (reader.ReadInt32() != 2*n || stream.Length - stream.Position < 2*n)
                    return new SupportResult("eligibility-size");
                var gates = reader.ReadBytes(2*n);
                for (int i = 0; i < n; i++)
                {
                    int owner = gates[i], reason = gates[n+i];
                    if (owner > count || (owner == 0) != (reason != 0)) return new SupportResult("eligibility", i);
                    if (owner != eligibility[i] || reason != eligibility[n+i])
                        return new SupportResult("eligibility-mismatch", i);
                }
                if (reader.ReadInt32() != 3*n || stream.Length - stream.Position < 12L*n)
                    return new SupportResult("adjacency-size");
                var twins = new int[3*n];
                for (int i = 0; i < twins.Length; i++) twins[i] = reader.ReadInt32();
                for (int i = 0; i < twins.Length; i++)
                {
                    if (!float.IsFinite(geometry.Vertex(i).sqrMagnitude) ||
                        !float.IsFinite(geometry.Normal(i).sqrMagnitude) || !float.IsFinite(geometry.Texel(i).sqrMagnitude))
                        return new SupportResult("mesh", i/3);
                    int t = twins[i];
                    if (t == -1) continue;
                    // Vector3.operator== is approximate. A baked UV seam requires the same two endpoints.
                    if (t < 0 || t >= twins.Length || t/3 == i/3 || twins[t] != i ||
                        !geometry.Vertex(i).Equals(geometry.Vertex(Next(t))) ||
                        !geometry.Vertex(Next(i)).Equals(geometry.Vertex(t)))
                        return new SupportResult("adjacency", i/3);
                }

                if (reader.ReadInt32() != count + 2) return new SupportResult("coverage-size");
                var planes = new CoveragePlane[count + 2];
                for (int i = 0; i < planes.Length; i++)
                {
                    int w = reader.ReadInt32(), h = reader.ReadInt32(), size = reader.ReadInt32();
                    if (w < 1 || h < 1 || (long)w*h > int.MaxValue || size != ((long)w*h + 7)/8 ||
                        size > stream.Length - stream.Position) return new SupportResult("coverage-size");
                    planes[i] = new CoveragePlane(w, h, reader.ReadBytes(size));
                }
                if (stream.Position != length) return new SupportResult("support-size");
                package = new SurfacePackage(rest, geometry, gates, twins, planes, expected.MaskIndices, digest);
                return new SupportResult(null);
            }
            catch (Exception e) when (e is IOException or FormatException or ArgumentException)
            {
                return new SupportResult("support-size");
            }
        }

        internal static int Next(int edge) => edge % 3 == 2 ? edge - 2 : edge + 1;
        internal int Twin(int edge) => twins[edge];
        internal int Owner(int face) => gates[face];
        internal bool Matches(byte[] other) => gates.AsSpan().SequenceEqual(other);
        internal string GateError(int face) => gates[face] == 0 ? "excluded:" + gates[Geometry.FaceCount + face] : null;

        // Intersect each closed texel row with the convex UV patch. Its x projection is a
        // single interval. Lines, points and both sides of a cell boundary are included.
        internal string CoverageError(int face, List<Vector2> patch)
        {
            foreach (var uv in patch)
                if (!(uv.x >= 0 && uv.x <= 1 && uv.y >= 0 && uv.y <= 1)) return "uv";
            if (!Covers(maps[maskIndices[gates[face]-1]], patch, true)) return "owner-mask";
            if (!Covers(maps[maps.Length-2], patch, true)) return "zones";
            return Covers(maps[maps.Length-1], patch, false) ? null : "exclude";
        }

        static bool Covers(in CoveragePlane plane, List<Vector2> patch, bool required)
        {
            float low = 1, high = 0;
            foreach (var p in patch) { low = Mathf.Min(low, p.y); high = Mathf.Max(high, p.y); }
            int w = plane.Width, h = plane.Height;
            // Round out by a few float ulps in UV, also when clipping to each scan line.
            // The same exact texel boundary may be approached from either UV island.
            const double uvError = 5e-7;
            int y0 = Math.Max(0, (int)Math.Ceiling((low-uvError)*h) - 1);
            int y1 = Math.Min(h - 1, (int)Math.Floor((high+uvError)*h));
            for (int y = y0; y <= y1; y++)
            {
                double bottom = y - uvError*h, top = y + 1 + uvError*h;
                double min = w, max = 0;
                var a = patch[patch.Count-1];
                foreach (var b in patch)
                {
                    double ay = (double)a.y*h, by = (double)b.y*h;
                    double ax = (double)a.x*w, bx = (double)b.x*w;
                    a = b;
                    if (Math.Max(ay, by) < bottom || Math.Min(ay, by) > top) continue;
                    if (ay != by)
                    {
                        double slope = (bx - ax)/(by - ay);
                        bx = ax + (Math.Clamp(by, bottom, top) - ay)*slope;
                        ax += (Math.Clamp(ay, bottom, top) - ay)*slope;
                    }
                    min = Math.Min(min, Math.Min(ax, bx));
                    max = Math.Max(max, Math.Max(ax, bx));
                }
                int end = Math.Min(w-1, (int)Math.Floor(max + uvError*w));
                for (int x = Math.Max(0, (int)Math.Ceiling(min - uvError*w)-1); x <= end; x++)
                {
                    int bit = y*w+x;
                    if (((plane.Bits[bit >> 3] & (1 << (bit & 7))) != 0) != required) return false;
                }
            }
            return true;
        }
    }
}
