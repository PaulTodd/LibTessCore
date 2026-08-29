using System;
using System.Linq;
using System.Runtime.CompilerServices;
using NUnit.Framework;
#if DOUBLE
using LibTessCore.Double;
#else
using LibTessCore;
#endif

namespace LibTessCore.Tests
{
    /// <summary>
    /// Instance-lifecycle tests: empty results, exception recovery, callback
    /// retention, Reset/TrimExcess, degenerate inputs, and repeated mixed-state
    /// transitions. These pin down the guarantees the XML docs make.
    /// </summary>
    [TestFixture]
    public class LifecycleTests
    {
        static readonly DataLoader Loader = new DataLoader();

        static ContourVertex[] Square(float offset = 0, object data = null) => new[]
        {
            new ContourVertex(new Vec3(offset + 0, offset + 0, 0), data),
            new ContourVertex(new Vec3(offset + 1, offset + 0, 0), data),
            new ContourVertex(new Vec3(offset + 1, offset + 1, 0), data),
            new ContourVertex(new Vec3(offset + 0, offset + 1, 0), data),
        };

        static DataLoader.Asset Asset(string name) => Loader.Assets.Single(a => a.Name == name);

        static ulong CorpusHash(Tess tess, string asset = "star-intersect")
        {
            PolyConvert.ToTess(Asset(asset).Polygons, tess);
            tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3);
            return SnapshotTests.HashResult(tess, new SnapshotTests.Mode { ElementType = ElementType.Polygons, PolySize = 3 });
        }

        // ---- empty results ---------------------------------------------------

        [Test]
        public void NoInput_ProducesEmptyArrays_NotNull()
        {
            var tess = new Tess();
            Assert.That(tess.Vertices, Is.Not.Null.And.Empty);
            Assert.That(tess.Elements, Is.Not.Null.And.Empty);

            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.Zero);
            Assert.That(tess.VertexCount, Is.Zero);
            Assert.That(tess.Vertices, Is.Not.Null.And.Empty);
            Assert.That(tess.Elements, Is.Not.Null.And.Empty);
        }

        [Test]
        public void NoInput_WithReuseBuffers_DropsStaleDataAndReportsZeroCounts()
        {
            var tess = new Tess { ReuseOutputBuffers = true };
            var payload = new object();
            tess.AddContour(Square(0, payload));
            tess.Tessellate();
            Assert.That(tess.VertexCount, Is.EqualTo(4));

            // A no-input call must not leave last run's payloads reachable.
            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.Zero);
            Assert.That(tess.VertexCount, Is.Zero);
            for (int i = 0; i < tess.Vertices.Length; i++)
            {
                Assert.That(tess.Vertices[i].Data, Is.Null, "stale payload at slot " + i);
            }
        }

        [Test]
        public void ToggleReuseBuffers_BetweenCalls_StaysCorrect()
        {
            var tess = new Tess { ReuseOutputBuffers = true };
            tess.AddContour(Square());
            tess.Tessellate();
            var recycled = tess.Elements;

            tess.ReuseOutputBuffers = false;
            tess.AddContour(Square());
            tess.Tessellate();
            Assert.That(tess.Elements, Is.Not.SameAs(recycled));
            Assert.That(tess.ElementCount, Is.EqualTo(2));

            tess.ReuseOutputBuffers = true;
            tess.AddContour(Square());
            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.EqualTo(2));
        }

        // ---- callback retention ----------------------------------------------

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference TessellateWithCallbackTarget(Tess tess, bool addContour)
        {
            // The closure captures the target; the callback must NOT return it,
            // because a returned payload legitimately lives on in Vertices[].Data.
            // What must die with the call is the delegate reference itself.
            var target = new object();
            CombineCallback callback = (pos, data, weights) => { GC.KeepAlive(target); return null; };
            if (addContour)
            {
                PolyConvert.ToTess(Asset("star-intersect").Polygons, tess);
            }
            tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3, callback);
            return new WeakReference(target);
        }

        static void AssertCollected(WeakReference weak, string what)
        {
            for (int i = 0; i < 10 && weak.IsAlive; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
            Assert.That(weak.IsAlive, Is.False, what + " is still reachable after collection");
        }

        [Test]
        public void CombineCallback_IsNotRetained_AfterSuccessfulCall()
        {
            var tess = new Tess();
            var weak = TessellateWithCallbackTarget(tess, addContour: true);
            AssertCollected(weak, "combine callback target (successful call)");
            GC.KeepAlive(tess);
        }

        [Test]
        public void CombineCallback_IsNotRetained_AfterNoInputCall()
        {
            var tess = new Tess();
            var weak = TessellateWithCallbackTarget(tess, addContour: false);
            AssertCollected(weak, "combine callback target (no-input call)");
            GC.KeepAlive(tess);
        }

        // ---- exception recovery ----------------------------------------------

        [Test]
        public void ThrowingCombineCallback_LeavesInstanceEmptyAndReusable()
        {
            ulong expected = CorpusHash(new Tess());

            var tess = new Tess();
            PolyConvert.ToTess(Asset("star-intersect").Polygons, tess);
            var boom = new InvalidTimeZoneException("combine failure");
            var thrown = Assert.Throws<InvalidTimeZoneException>(
                () => tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3,
                    (pos, data, weights) => throw boom));
            Assert.That(thrown, Is.SameAs(boom));

            // Deterministic empty result right after the failure...
            Assert.That(tess.ElementCount, Is.Zero);
            Assert.That(tess.VertexCount, Is.Zero);
            Assert.That(tess.Vertices, Is.Not.Null);
            Assert.That(tess.Elements, Is.Not.Null);

            // ...and the same instance immediately produces a bit-identical
            // result to a fresh one.
            Assert.That(CorpusHash(tess), Is.EqualTo(expected));
        }

        // ---- Reset / TrimExcess ----------------------------------------------

        [Test]
        public void Reset_DiscardsPendingContours_KeepsInstanceUsable()
        {
            ulong expected = CorpusHash(new Tess());

            var tess = new Tess();
            tess.AddContour(Square());
            tess.Reset();

            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.Zero, "reset should have discarded the pending contour");

            Assert.That(CorpusHash(tess), Is.EqualTo(expected));
        }

        [Test]
        public void TrimExcess_ReleasesArenaStorage_AndStaysExact()
        {
            ulong expected = CorpusHash(new Tess(), "nazca_monkey");

            var tess = new Tess();
            Assert.That(CorpusHash(tess, "nazca_monkey"), Is.EqualTo(expected));

            tess.TrimExcess();
            // Arena-level proof that the high-water storage is gone.
            Assert.That(TessProbe.ArenaBytes(tess), Is.Zero, "arenas should be empty after TrimExcess");
            Assert.That(tess.Vertices, Is.Not.Null.And.Empty);
            Assert.That(tess.Elements, Is.Not.Null.And.Empty);

            Assert.That(CorpusHash(tess, "nazca_monkey"), Is.EqualTo(expected));
        }

        [Test]
        public void NewInstance_AllocatesNoArenas()
        {
            Assert.That(TessProbe.ArenaBytes(new Tess()), Is.Zero,
                "a Tess that never tessellated should not be holding arena arrays");
        }

        [Test]
        public void RepeatedLifecycle_MixedTransitions_EndsExact()
        {
            ulong expected = CorpusHash(new Tess());

            var tess = new Tess { ReuseOutputBuffers = true };
            for (int round = 0; round < 3; round++)
            {
                Assert.That(CorpusHash(tess), Is.EqualTo(expected), "round " + round);

                tess.AddContour(Square());
                tess.Reset();

                Assert.Throws<InvalidTimeZoneException>(() =>
                {
                    PolyConvert.ToTess(Asset("star-intersect").Polygons, tess);
                    tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3,
                        (pos, data, weights) => throw new InvalidTimeZoneException());
                });

                if (round == 1)
                {
                    tess.TrimExcess();
                }
            }
            Assert.That(CorpusHash(tess), Is.EqualTo(expected), "after final round");
        }

        // ---- degenerate and adversarial inputs --------------------------------

        [Test]
        public void DegenerateContours_ProduceEmptyResults_NotCrashes()
        {
            var tess = new Tess();
            tess.AddContour(Array.Empty<ContourVertex>());
            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.Zero);

            tess.AddContour(new[] { new ContourVertex(new Vec3(1, 1, 0)) });
            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.Zero);

            tess.AddContour(new[] { new ContourVertex(new Vec3(0, 0, 0)), new ContourVertex(new Vec3(1, 0, 0)) });
            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.Zero);

            // Every point identical: nothing tessellatable either.
            tess.AddContour(Enumerable.Repeat(new ContourVertex(new Vec3(2, 2, 0)), 5).ToArray());
            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.Zero);

            // And the instance is still healthy.
            tess.AddContour(Square());
            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.EqualTo(2));
        }

        [Test]
        public void DuplicateConsecutivePoints_AreMergedAway()
        {
            var square = Square();
            var withDupes = new[]
            {
                square[0], square[0], square[1], square[2], square[2], square[2], square[3],
            };
            var tess = new Tess();
            tess.AddContour(withDupes);
            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.EqualTo(2));
            Assert.That(tess.VertexCount, Is.EqualTo(4));
        }

        [Test]
        public void CoincidentContours_TwoIdenticalSquares_AreHandled()
        {
            foreach (var rule in new[] { WindingRule.EvenOdd, WindingRule.NonZero, WindingRule.AbsGeqTwo })
            {
                var tess = new Tess();
                tess.AddContour(Square());
                tess.AddContour(Square());
                tess.Tessellate(rule, ElementType.Polygons, 3);

                for (int i = 0; i < tess.ElementCount * 3; i++)
                {
                    int index = tess.Elements[i];
                    Assert.That(index == Tess.Undef || (index >= 0 && index < tess.VertexCount), Is.True,
                        rule + ": element index out of range");
                }
                // Winding 2 inside: NonZero and AbsGeqTwo must fill the square.
                if (rule != WindingRule.EvenOdd)
                {
                    Assert.That(tess.ElementCount, Is.GreaterThanOrEqualTo(2), rule.ToString());
                }
            }
        }

        [Test]
        public void LargeConvexContour_TriangulatesCompletely()
        {
            const int n = 10000;
            var contour = new ContourVertex[n];
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n;
                contour[i].Position = new Vec3((float)Math.Cos(a) * 100, (float)Math.Sin(a) * 100, 0);
            }
            var tess = new Tess();
            tess.AddContour(contour);
            tess.Tessellate();

            // Any triangulation of a simple n-gon has exactly n-2 triangles.
            Assert.That(tess.VertexCount, Is.EqualTo(n));
            Assert.That(tess.ElementCount, Is.EqualTo(n - 2));
        }
    }

    /// <summary>Internal-state probe (via InternalsVisibleTo) for memory assertions.</summary>
    static class TessProbe
    {
        public static long ArenaBytes(Tess tess)
        {
            var mesh = typeof(Tess)
                .GetField("_mesh", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .GetValue(tess);
            long total = 0;
            foreach (var name in new[] { "_verts", "_st", "_vertData", "_faces", "_edges" })
            {
                var arr = (Array)mesh.GetType()
                    .GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)
                    .GetValue(mesh);
                total += arr.Length;
            }
            var regions = (Array)typeof(Tess)
                .GetField("_regions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                .GetValue(tess);
            total += regions.Length;
            return total;
        }
    }
}
