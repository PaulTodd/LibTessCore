using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
#if DOUBLE
using LibTessCore.Double;
#else
using LibTessCore;
#endif

namespace LibTessCore.Tests
{
    /// <summary>
    /// Structural contracts of the three output modes, plus the combine
    /// callback's data/weight contract at self-intersections — properties the
    /// index goldens cannot express.
    /// </summary>
    [TestFixture]
    public class OutputModeTests
    {
        static readonly DataLoader Loader = new DataLoader();

        static DataLoader.Asset Asset(string name) => Loader.Assets.Single(a => a.Name == name);

        static Tess Run(string asset, WindingRule rule, ElementType type, int polySize)
        {
            var tess = new Tess();
            PolyConvert.ToTess(Asset(asset).Polygons, tess);
            tess.Tessellate(rule, type, polySize);
            return tess;
        }

        [TestCase("dude", 3)]
        [TestCase("dude", 6)]
        [TestCase("redbook-winding", 3)]
        public void ConnectedPolygons_NeighboursAreReciprocal(string asset, int polySize)
        {
            var tess = Run(asset, WindingRule.EvenOdd, ElementType.ConnectedPolygons, polySize);
            Assert.That(tess.ElementCount, Is.GreaterThan(0));

            int stride = polySize * 2;
            // neighbours[face] = set of neighbour face ids it references
            var neighbours = new HashSet<(int face, int other)>();
            for (int f = 0; f < tess.ElementCount; f++)
            {
                for (int k = 0; k < polySize; k++)
                {
                    int other = tess.Elements[f * stride + polySize + k];
                    if (other == Tess.Undef)
                    {
                        continue;
                    }
                    Assert.That(other, Is.InRange(0, tess.ElementCount - 1), "neighbour id out of range");
                    Assert.That(other, Is.Not.EqualTo(f), "face lists itself as neighbour");
                    neighbours.Add((f, other));
                }
            }
            foreach (var (face, other) in neighbours)
            {
                Assert.That(neighbours.Contains((other, face)), Is.True,
                    $"face {face} lists {other} but not vice versa");
            }
        }

        [TestCase("dude")]
        [TestCase("redbook-winding")]
        [TestCase("clipper")]
        public void BoundaryContours_RangesArePackedAndComplete(string asset)
        {
            var tess = Run(asset, WindingRule.EvenOdd, ElementType.BoundaryContours, 3);
            Assert.That(tess.ElementCount, Is.GreaterThan(0));

            int expectedStart = 0;
            for (int i = 0; i < tess.ElementCount; i++)
            {
                int start = tess.Elements[i * 2];
                int count = tess.Elements[i * 2 + 1];
                Assert.That(start, Is.EqualTo(expectedStart), "contour ranges must be packed in order");
                Assert.That(count, Is.GreaterThanOrEqualTo(3), "a boundary contour needs at least 3 vertices");
                expectedStart += count;
            }
            Assert.That(expectedStart, Is.EqualTo(tess.VertexCount), "ranges must cover the vertex array exactly");
        }

        // ---- combine callback contract ---------------------------------------

        static ContourVertex[] SquareAt(float x0, float y0, float x1, float y1, object data) => new[]
        {
            new ContourVertex(new Vec3(x0, y0, 0), data),
            new ContourVertex(new Vec3(x1, y0, 0), data),
            new ContourVertex(new Vec3(x1, y1, 0), data),
            new ContourVertex(new Vec3(x0, y1, 0), data),
        };

        [Test]
        public void Combine_ReceivesFourSourcesAndHalfSplitWeights()
        {
            // Two axis-aligned squares whose boundaries cross at exactly
            // (2,1) and (1,2).
            var a = new object();
            var b = new object();
            var calls = new List<(Vec3 pos, object[] data, float[] weights)>();
            var marker = new object();

            var tess = new Tess();
            tess.AddContour(SquareAt(0, 0, 2, 2, a));
            tess.AddContour(SquareAt(1, 1, 3, 3, b));
            tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3,
                (pos, data, weights) =>
                {
                    calls.Add((pos, (object[])data.Clone(), (float[])weights.Clone()));
                    return marker;
                });

            Assert.That(calls.Count, Is.EqualTo(2), "exactly two boundary crossings expected");
            foreach (var (pos, data, weights) in calls)
            {
                Assert.That(data.Length, Is.EqualTo(4));
                Assert.That(weights.Length, Is.EqualTo(4));
                // Each generating edge contributes half the total weight,
                // split between its endpoints (see VertexWeights).
                Assert.That(weights[0] + weights[1], Is.EqualTo(0.5f).Within(1e-3f));
                Assert.That(weights[2] + weights[3], Is.EqualTo(0.5f).Within(1e-3f));
                Assert.That(weights.All(w => w >= 0 && w <= 0.5f), Is.True, "weights out of range");
                Assert.That(data.All(d => ReferenceEquals(d, a) || ReferenceEquals(d, b)), Is.True,
                    "combine data must be the source payloads");
                Assert.That(data.Count(d => ReferenceEquals(d, a)), Is.EqualTo(2), "two endpoints from each edge");
            }

            var positions = calls.Select(c => (c.pos.X, c.pos.Y)).OrderBy(p => p.X).ToArray();
            Assert.That(positions[0].X, Is.EqualTo(1).Within(1e-4f));
            Assert.That(positions[0].Y, Is.EqualTo(2).Within(1e-4f));
            Assert.That(positions[1].X, Is.EqualTo(2).Within(1e-4f));
            Assert.That(positions[1].Y, Is.EqualTo(1).Within(1e-4f));

            // The returned payload lands on the generated output vertices, at
            // the same coordinates the callback saw.
            var generated = Enumerable.Range(0, tess.VertexCount)
                .Where(i => ReferenceEquals(tess.Vertices[i].Data, marker))
                .Select(i => (tess.Vertices[i].Position.X, tess.Vertices[i].Position.Y))
                .OrderBy(p => p.X)
                .ToArray();
            Assert.That(generated.Length, Is.EqualTo(2));
            Assert.That(generated[0].X, Is.EqualTo(positions[0].X).Within(1e-6f));
            Assert.That(generated[1].X, Is.EqualTo(positions[1].X).Within(1e-6f));
        }

        [Test]
        public void Combine_IsNotCalled_WithoutIntersections()
        {
            int calls = 0;
            var tess = new Tess();
            tess.AddContour(SquareAt(0, 0, 1, 1, null));
            tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3,
                (pos, data, weights) => { calls++; return null; });
            Assert.That(calls, Is.Zero);
            Assert.That(tess.ElementCount, Is.EqualTo(2));
        }

        [Test]
        public void GeneratedVertices_WithoutCallback_CarryNullData()
        {
            var a = new object();
            var b = new object();
            var tess = new Tess();
            tess.AddContour(SquareAt(0, 0, 2, 2, a));
            tess.AddContour(SquareAt(1, 1, 3, 3, b));
            tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3);

            int generated = 0;
            for (int i = 0; i < tess.VertexCount; i++)
            {
                if (tess.Vertices[i].Data == null)
                {
                    generated++;
                }
            }
            Assert.That(generated, Is.EqualTo(2), "the two crossing points carry no payload without a callback");
        }
    }
}
