using System;
using System.Collections.Generic;
using NUnit.Framework;
#if DOUBLE
using LibTessCore.Double;
#else
using LibTessCore;
#endif

namespace LibTessCore.Tests
{
    /// <summary>
    /// Public-contract tests: invalid input is rejected with a specific
    /// argument exception BEFORE any state changes, so an instance that
    /// rejected a call keeps its pending contours and remains fully usable.
    /// </summary>
    [TestFixture]
    public class ContractTests
    {
        static ContourVertex[] Square() => new[]
        {
            new ContourVertex(new Vec3(0, 0, 0)),
            new ContourVertex(new Vec3(1, 0, 0)),
            new ContourVertex(new Vec3(1, 1, 0)),
            new ContourVertex(new Vec3(0, 1, 0)),
        };

        [Test]
        public void AddContour_NullInput_Throws()
        {
            var tess = new Tess();
            Assert.Throws<ArgumentNullException>(() => tess.AddContour((ContourVertex[])null));
            Assert.Throws<ArgumentNullException>(() => tess.AddContour((IList<ContourVertex>)null));
        }

        [Test]
        public void AddContour_UnknownOrientation_Throws()
        {
            var tess = new Tess();
            Assert.Throws<ArgumentOutOfRangeException>(() => tess.AddContour(Square(), (ContourOrientation)99));
        }

        [Test]
        public void AddContour_NonFiniteCoordinate_ThrowsAndLeavesPendingContoursIntact()
        {
            var tess = new Tess();
            tess.AddContour(Square());

            var bad = Square();
            bad[2].Position = new Vec3(float.NaN, 1, 0);
            Assert.Throws<ArgumentException>(() => tess.AddContour(bad));

            bad = Square();
            bad[0].Position = new Vec3(0, float.PositiveInfinity, 0);
            Assert.Throws<ArgumentException>(() => tess.AddContour(bad));

            // The rejected contours must not have touched the mesh: the square
            // added before them still tessellates alone.
            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.EqualTo(2));
            Assert.That(tess.VertexCount, Is.EqualTo(4));
        }

        [Test]
        public void Tessellate_UnknownEnums_Throw()
        {
            var tess = new Tess();
            tess.AddContour(Square());
            Assert.Throws<ArgumentOutOfRangeException>(() => tess.Tessellate((WindingRule)77));
            Assert.Throws<ArgumentOutOfRangeException>(() => tess.Tessellate(WindingRule.EvenOdd, (ElementType)77));
        }

        [Test]
        public void Tessellate_PolySizeBelow3_ThrowsForPolygonOutputOnly()
        {
            var tess = new Tess();
            tess.AddContour(Square());
            Assert.Throws<ArgumentOutOfRangeException>(() => tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 2));
            Assert.Throws<ArgumentOutOfRangeException>(() => tess.Tessellate(WindingRule.EvenOdd, ElementType.ConnectedPolygons, 2));

            // BoundaryContours ignores polySize entirely.
            tess.Tessellate(WindingRule.EvenOdd, ElementType.BoundaryContours, 2);
            Assert.That(tess.ElementCount, Is.EqualTo(1));
        }

        [Test]
        public void Tessellate_NonFiniteNormal_Throws()
        {
            var tess = new Tess();
            tess.AddContour(Square());
            Assert.Throws<ArgumentException>(
                () => tess.Tessellate(normal: new Vec3(0, 0, float.NaN)));
        }

        [Test]
        public void Tessellate_RejectedCall_LeavesPendingContoursTessellatable()
        {
            var tess = new Tess();
            tess.AddContour(Square());
            Assert.Throws<ArgumentOutOfRangeException>(() => tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 2));

            // The rejection happened before any state change.
            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.EqualTo(2));
        }

        [Test]
        public void Tessellate_InvalidProjectionSettings_Throw()
        {
            var tess = new Tess { SUnitX = 0, SUnitY = 0 };
            tess.AddContour(Square());
            Assert.Throws<InvalidOperationException>(() => tess.Tessellate());

            tess = new Tess { SUnitX = float.NaN };
            tess.AddContour(Square());
            Assert.Throws<InvalidOperationException>(() => tess.Tessellate());
        }

        [Test]
        public void Tessellate_InvalidSentinelCoord_Throws()
        {
            foreach (var bad in new Real[] { 0.0f, -1.0f, Real.NaN, Real.PositiveInfinity })
            {
                var tess = new Tess { SentinelCoord = bad };
                tess.AddContour(Square());
                Assert.Throws<InvalidOperationException>(() => tess.Tessellate(), "SentinelCoord=" + bad);
            }
        }

        [Test]
        public void Tessellate_CoordinatesBeyondSentinelEnvelope_ThrowNotSupported()
        {
            // Finite but bigger than the sweep's sentinel coordinates: accepted
            // by AddContour, rejected at Tessellate before the sweep can corrupt
            // its dictionary ordering.
#if DOUBLE
            const double big = 5e150; // double sentinel default is 4e150
#else
            const float big = 5e30f;  // float sentinel default is 4e30
#endif
            var huge = new[]
            {
                new ContourVertex(new Vec3(0, 0, 0)),
                new ContourVertex(new Vec3(big, 0, 0)),
                new ContourVertex(new Vec3(big, big, 0)),
                new ContourVertex(new Vec3(0, big, 0)),
            };
            var tess = new Tess();
            tess.AddContour(huge);
            Assert.Throws<NotSupportedException>(() => tess.Tessellate());

            // The failure is clean: the instance takes new input immediately.
            tess.AddContour(Square());
            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.EqualTo(2));
        }

        [Test]
        public void Tessellate_LargeCoordinatesInsideEnvelope_Work()
        {
            const float big = 1e29f; // default float sentinel is 4e30
            var tess = new Tess();
            tess.AddContour(new[]
            {
                new ContourVertex(new Vec3(0, 0, 0)),
                new ContourVertex(new Vec3(big, 0, 0)),
                new ContourVertex(new Vec3(big, big, 0)),
                new ContourVertex(new Vec3(0, big, 0)),
            });
            tess.Tessellate();
            Assert.That(tess.ElementCount, Is.EqualTo(2));
            Assert.That(tess.VertexCount, Is.EqualTo(4));
        }

        [Test]
        public void Vec3_Normalize_ZeroLength_Throws()
        {
            var zero = Vec3.Zero;
            Assert.Throws<InvalidOperationException>(() => Vec3.Normalize(ref zero));

            var v = new Vec3(3, 0, 4);
            Vec3.Normalize(ref v);
            Assert.That(v.X, Is.EqualTo(0.6f).Within(1e-6f));
            Assert.That(v.Z, Is.EqualTo(0.8f).Within(1e-6f));
        }
    }
}
