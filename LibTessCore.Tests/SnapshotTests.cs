using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
#if DOUBLE
using LibTessCore.Double;
#else
using LibTessCore;
#endif

namespace LibTessCore.Tests
{
    /// <summary>
    /// Exact-output regression harness. Every corpus shape, winding rule and
    /// output mode has a recorded FNV-1a hash covering ElementCount,
    /// VertexCount, every meaningful element slot and the bitwise X/Y/Z of
    /// every output vertex. The legacy golden .testdat files only compare
    /// indices, so a change that moved a coordinate could pass unnoticed;
    /// these cannot. Data payloads are deliberately not hashed (they are
    /// reference-typed and covered by dedicated tests).
    ///
    /// An intentional baseline change is made by running the explicit
    /// RegenerateSnapshots test and explaining the resulting diff — never by
    /// regenerating to make a red run green.
    /// </summary>
    [TestFixture]
    public class SnapshotTests
    {
        static readonly DataLoader Loader = new DataLoader();

#if DOUBLE
        const string SnapshotFile = "snapshots-double.testdat";
#else
        const string SnapshotFile = "snapshots-float.testdat";
#endif

        public struct Mode
        {
            public ElementType ElementType;
            public int PolySize;

            public override string ToString() => ElementType + "/" + PolySize;
        }

        // Polygons/3 is the classic triangle output; Polygons/6 exercises
        // MergeConvexFaces; ConnectedPolygons adds the neighbour blocks;
        // BoundaryContours takes the SetWindingNumber path entirely.
        static readonly Mode[] Modes =
        {
            new Mode { ElementType = ElementType.Polygons, PolySize = 3 },
            new Mode { ElementType = ElementType.Polygons, PolySize = 6 },
            new Mode { ElementType = ElementType.ConnectedPolygons, PolySize = 3 },
            new Mode { ElementType = ElementType.BoundaryContours, PolySize = 3 },
        };

        public struct Case
        {
            public DataLoader.Asset Asset;
            public WindingRule Winding;
            public Mode Mode;

            public string Key => Asset.Name + "|" + Winding + "|" + Mode.ElementType + "|" + Mode.PolySize;

            public override string ToString() => Asset.Name + ", " + Winding + ", " + Mode;
        }

        public static Case[] Cases()
        {
            var cases = new List<Case>();
            foreach (var asset in Loader.Assets)
            {
                foreach (WindingRule winding in Enum.GetValues(typeof(WindingRule)))
                {
                    foreach (var mode in Modes)
                    {
                        cases.Add(new Case { Asset = asset, Winding = winding, Mode = mode });
                    }
                }
            }
            return cases.ToArray();
        }

        // ---- hashing --------------------------------------------------------

        static int Stride(Mode mode) => mode.ElementType switch
        {
            ElementType.Polygons => mode.PolySize,
            ElementType.ConnectedPolygons => mode.PolySize * 2,
            ElementType.BoundaryContours => 2,
            _ => throw new ArgumentOutOfRangeException(nameof(mode))
        };

        static void Mix(ref ulong h, int v) => h = (h ^ (uint)v) * 1099511628211UL;

        // Coordinates are widened to double before taking bits: exact for the
        // float build, native for the double build, one code path for both.
        static void MixCoord(ref ulong h, double v)
        {
            long bits = BitConverter.DoubleToInt64Bits(v);
            Mix(ref h, (int)bits);
            Mix(ref h, (int)(bits >> 32));
        }

        public static ulong HashResult(Tess tess, Mode mode)
        {
            ulong h = 14695981039346656037UL;
            Mix(ref h, tess.ElementCount);
            Mix(ref h, tess.VertexCount);

            var elements = tess.Elements;
            int count = tess.ElementCount * Stride(mode);
            for (int i = 0; i < count; i++)
            {
                Mix(ref h, elements[i]);
            }

            var vertices = tess.Vertices;
            for (int i = 0; i < tess.VertexCount; i++)
            {
                MixCoord(ref h, vertices[i].Position.X);
                MixCoord(ref h, vertices[i].Position.Y);
                MixCoord(ref h, vertices[i].Position.Z);
            }
            return h;
        }

        static ulong RunCase(Tess tess, in Case c)
        {
            PolyConvert.ToTess(c.Asset.Polygons, tess);
            tess.Tessellate(c.Winding, c.Mode.ElementType, c.Mode.PolySize);
            return HashResult(tess, c.Mode);
        }

        // ---- golden file ----------------------------------------------------

        static Dictionary<string, ulong> _golden;

        static Dictionary<string, ulong> Golden()
        {
            if (_golden != null)
            {
                return _golden;
            }
            var golden = new Dictionary<string, ulong>();
            var resource = Assembly.GetExecutingAssembly().GetName().Name + ".TestData." + SnapshotFile;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resource))
            {
                Assert.That(stream, Is.Not.Null, "snapshot baseline resource missing: " + resource +
                    " — run RegenerateSnapshots once to create it");
                using var reader = new StreamReader(stream);
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (line.Length == 0 || line.StartsWith("#"))
                    {
                        continue;
                    }
                    int split = line.LastIndexOf(' ');
                    golden[line.Substring(0, split)] = ulong.Parse(line.Substring(split + 1),
                        System.Globalization.NumberStyles.HexNumber);
                }
            }
            return _golden = golden;
        }

        // ---- the tests ------------------------------------------------------

        [Test, TestCaseSource(nameof(Cases))]
        public void Snapshot_FreshInstance_MatchesGolden(Case c)
        {
            ulong hash = RunCase(new Tess(), in c);
            Assert.That(Golden().TryGetValue(c.Key, out var expected), Is.True, "no baseline for " + c.Key);
            Assert.That(hash.ToString("X16"), Is.EqualTo(expected.ToString("X16")), c.ToString());
        }

        [Test]
        public void Snapshot_ReusedInstances_MatchGolden()
        {
            // One plain recycled instance and one with ReuseOutputBuffers,
            // driven through every case in sequence. Interleaving the output
            // modes stresses the buffer-reuse paths far harder than repeating
            // one mode: BoundaryContours after Polygons/6 shrinks both arrays.
            var recycled = new Tess();
            var recycledBuffers = new Tess { ReuseOutputBuffers = true };

            foreach (var c in Cases())
            {
                Assert.That(Golden().TryGetValue(c.Key, out var expected), Is.True, "no baseline for " + c.Key);
                Assert.That(RunCase(recycled, in c).ToString("X16"),
                    Is.EqualTo(expected.ToString("X16")), "recycled instance: " + c);
                Assert.That(RunCase(recycledBuffers, in c).ToString("X16"),
                    Is.EqualTo(expected.ToString("X16")), "recycled buffers: " + c);
            }
        }

        [Test]
        public void Snapshot_ContourOverloads_Agree()
        {
            // The array, span and IList AddContour overloads must feed the mesh
            // identically. Checked against the golden hash so a shared drift in
            // all three cannot slip through either.
            foreach (var asset in Loader.Assets)
            {
                foreach (WindingRule winding in Enum.GetValues(typeof(WindingRule)))
                {
                    var mode = Modes[0];
                    var key = asset.Name + "|" + winding + "|" + mode.ElementType + "|" + mode.PolySize;
                    Assert.That(Golden().TryGetValue(key, out var expected), Is.True, "no baseline for " + key);

                    var byArray = new Tess();
                    var bySpan = new Tess();
                    var byList = new Tess();
                    foreach (var poly in asset.Polygons)
                    {
                        var v = new ContourVertex[poly.Count];
                        for (int i = 0; i < poly.Count; i++)
                        {
                            v[i].Position = new Vec3(poly[i].X, poly[i].Y, poly[i].Z);
                            v[i].Data = poly[i].Color;
                        }
                        byArray.AddContour(v, poly.Orientation);
                        bySpan.AddContour(v.AsSpan(), poly.Orientation);
                        byList.AddContour(new List<ContourVertex>(v), poly.Orientation);
                    }
                    byArray.Tessellate(winding, mode.ElementType, mode.PolySize);
                    bySpan.Tessellate(winding, mode.ElementType, mode.PolySize);
                    byList.Tessellate(winding, mode.ElementType, mode.PolySize);

                    string where = asset.Name + ", " + winding;
                    ulong hash = HashResult(byArray, mode);
                    Assert.That(hash.ToString("X16"), Is.EqualTo(expected.ToString("X16")), "array overload: " + where);
                    Assert.That(HashResult(bySpan, mode), Is.EqualTo(hash), "span overload differs: " + where);
                    Assert.That(HashResult(byList, mode), Is.EqualTo(hash), "IList overload differs: " + where);
                }
            }
        }

        [Test, Explicit("Rewrites the snapshot baseline from current library output. " +
            "Run with: dotnet test --filter Name~RegenerateSnapshots — then explain the diff.")]
        public void RegenerateSnapshots()
        {
            var lines = new List<string>
            {
                "# Exact-output baselines: asset|winding|elementType|polySize <FNV-1a of counts, elements, bitwise vertex coordinates>",
                "# Regenerate only for an intentional, explained output change (see SnapshotTests)."
            };
            foreach (var c in Cases())
            {
                lines.Add(c.Key + " " + RunCase(new Tess(), in c).ToString("X16"));
            }
            File.WriteAllLines(Path.Combine(UnitTests.TestDataPath, SnapshotFile), lines);
        }
    }
}
