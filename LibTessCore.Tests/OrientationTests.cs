using System;
using NUnit.Framework;
#if DOUBLE
using LibTessCore.Double;
#else
using LibTessCore;
#endif

namespace LibTessCore.Tests
{
    /// <summary>
    /// Semantic tests for forced contour orientation, in the standard Cartesian
    /// XY convention: positive shoelace signed area = counterclockwise.
    ///
    /// The probe pins the normal to +Z, which makes the sweep plane exactly
    /// (s,t) = (x,y) and disables the auto-normal orientation correction. A
    /// contour that is effectively CCW carries winding +1, so
    /// WindingRule.Positive fills it and leaves an effectively CW contour
    /// empty; WindingRule.Negative mirrors that. This validates the geometry
    /// of the orientation option itself, independent of any index baseline.
    /// </summary>
    [TestFixture]
    public class OrientationTests
    {
        static readonly Vec3 PlusZ = new Vec3(0, 0, 1);

        static ContourVertex[] Square(bool counterClockwise)
        {
            var ccw = new[]
            {
                new ContourVertex(new Vec3(0, 0, 0)),
                new ContourVertex(new Vec3(1, 0, 0)),
                new ContourVertex(new Vec3(1, 1, 0)),
                new ContourVertex(new Vec3(0, 1, 0)),
            };
            if (counterClockwise)
            {
                return ccw;
            }
            Array.Reverse(ccw);
            return ccw;
        }

        static int Fill(bool inputCcw, ContourOrientation forced, WindingRule rule)
        {
            var tess = new Tess();
            tess.AddContour(Square(inputCcw), forced);
            tess.Tessellate(rule, ElementType.Polygons, 3, null, PlusZ);
            return tess.ElementCount;
        }

        // ---- Original: input orientation is preserved -----------------------

        [Test]
        public void Original_CcwInput_FillsPositive()
        {
            Assert.That(Fill(inputCcw: true, ContourOrientation.Original, WindingRule.Positive), Is.EqualTo(2));
            Assert.That(Fill(inputCcw: true, ContourOrientation.Original, WindingRule.Negative), Is.EqualTo(0));
        }

        [Test]
        public void Original_CwInput_FillsNegative()
        {
            Assert.That(Fill(inputCcw: false, ContourOrientation.Original, WindingRule.Positive), Is.EqualTo(0));
            Assert.That(Fill(inputCcw: false, ContourOrientation.Original, WindingRule.Negative), Is.EqualTo(2));
        }

        // ---- Forced CounterClockwise: result is always CCW ------------------

        [Test]
        public void ForcedCcw_CwInput_IsReversedToCcw()
        {
            Assert.That(Fill(inputCcw: false, ContourOrientation.CounterClockwise, WindingRule.Positive), Is.EqualTo(2));
            Assert.That(Fill(inputCcw: false, ContourOrientation.CounterClockwise, WindingRule.Negative), Is.EqualTo(0));
        }

        [Test]
        public void ForcedCcw_CcwInput_IsKeptCcw()
        {
            Assert.That(Fill(inputCcw: true, ContourOrientation.CounterClockwise, WindingRule.Positive), Is.EqualTo(2));
            Assert.That(Fill(inputCcw: true, ContourOrientation.CounterClockwise, WindingRule.Negative), Is.EqualTo(0));
        }

        // ---- Forced Clockwise: result is always CW ---------------------------

        [Test]
        public void ForcedCw_CcwInput_IsReversedToCw()
        {
            Assert.That(Fill(inputCcw: true, ContourOrientation.Clockwise, WindingRule.Positive), Is.EqualTo(0));
            Assert.That(Fill(inputCcw: true, ContourOrientation.Clockwise, WindingRule.Negative), Is.EqualTo(2));
        }

        [Test]
        public void ForcedCw_CwInput_IsKeptCw()
        {
            Assert.That(Fill(inputCcw: false, ContourOrientation.Clockwise, WindingRule.Positive), Is.EqualTo(0));
            Assert.That(Fill(inputCcw: false, ContourOrientation.Clockwise, WindingRule.Negative), Is.EqualTo(2));
        }
    }
}
