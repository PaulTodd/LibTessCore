using System;
using System.Collections.Generic;
using NUnit.Framework;
#if DOUBLE
using LibTessCore.Double;
#else
using LibTessCore;
#endif

namespace LibTessCore.Tests;

[TestFixture]
public class AllocationTests
{
    static ContourVertex[] Circle(int count, object data = null)
    {
        var contour = new ContourVertex[count];
        for (int i = 0; i < count; i++)
        {
            double angle = 2 * Math.PI * i / count;
            contour[i] = new ContourVertex(new Vec3((Real)(100 * Math.Cos(angle)), (Real)(100 * Math.Sin(angle)), 0), data);
        }
        return contour;
    }

    [Test]
    public void DefaultOverload_WithReusedBuffers_AllocatesNothing(
        [Values(ElementType.Polygons, ElementType.ConnectedPolygons, ElementType.BoundaryContours)] ElementType output,
        [Values("array", "span", "list")] string input)
    {
        // Crossed contours exercise generated vertices without a callback, as
        // well as clearing references in the reused output and mesh buffers.
        var payload = new object();
        var contour = new[]
        {
            new ContourVertex(new Vec3(0, 0, 0), payload),
            new ContourVertex(new Vec3(2, 2, 0), payload),
            new ContourVertex(new Vec3(0, 2, 0), payload),
            new ContourVertex(new Vec3(2, 0, 0), payload),
        };
        IList<ContourVertex> list = new List<ContourVertex>(contour);
        var tess = new Tess { ReuseOutputBuffers = true };
        void Pass()
        {
            if (input == "span") tess.AddContour(contour.AsSpan());
            else if (input == "list") tess.AddContour(list);
            else tess.AddContour(contour);
            tess.Tessellate(elementType: output);
        }

        for (int i = 0; i < 20; i++) Pass();
        var mode = new SnapshotTests.Mode { ElementType = output, PolySize = 3 };
        ulong expected = SnapshotTests.HashResult(tess, mode);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 32; i++) Pass();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.That(allocated, Is.Zero, "the default overload must not allocate a callback closure");
        Assert.That(tess.ElementCount, Is.GreaterThan(0));
        Assert.That(SnapshotTests.HashResult(tess, mode), Is.EqualTo(expected));
    }

    [TestCase(ElementType.Polygons)]
    [TestCase(ElementType.ConnectedPolygons)]
    [TestCase(ElementType.BoundaryContours)]
    public void GraduallyLargerResults_AmortizeAllocations_AndStayExact(ElementType output)
    {
        var contours = new ContourVertex[201][];
        for (int i = 0; i < contours.Length; i++) contours[i] = Circle(1000 + i);
        var tess = new Tess { ReuseOutputBuffers = true };
        tess.AddContour(contours[0]);
        tess.Tessellate(elementType: output);

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 1; i < contours.Length; i++)
        {
            tess.AddContour(contours[i]);
            tess.Tessellate(elementType: output);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        // Exact-sized queue and output growth cost several MB for this ramp.
        // Allow ample room for arena growth in both precision configurations.
        Assert.That(allocated, Is.LessThan(1024 * 1024), "gradual growth should require only occasional buffer allocations");

        var fresh = new Tess();
        fresh.AddContour(contours[^1]);
        fresh.Tessellate(elementType: output);
        var mode = new SnapshotTests.Mode { ElementType = output, PolySize = 3 };
        Assert.That(SnapshotTests.HashResult(tess, mode), Is.EqualTo(SnapshotTests.HashResult(fresh, mode)));
    }

    [Test]
    public void ReusedBuffers_AfterGrowthAndShrink_ClearPayloadsAndKeepExactOutput()
    {
        var tess = new Tess { ReuseOutputBuffers = true };
        foreach (int count in new[] { 17, 33, 65 })
        {
            tess.AddContour(Circle(count, new object()));
            tess.Tessellate();
        }
        var vertices = tess.Vertices;
        var small = Circle(4);
        tess.AddContour(small);
        tess.Tessellate(elementType: ElementType.ConnectedPolygons);
        Assert.That(tess.Vertices, Is.SameAs(vertices));
        foreach (var vertex in tess.Vertices) Assert.That(vertex.Data, Is.Null);

        var fresh = new Tess();
        fresh.AddContour(small);
        fresh.Tessellate(elementType: ElementType.ConnectedPolygons);
        var mode = new SnapshotTests.Mode { ElementType = ElementType.ConnectedPolygons, PolySize = 3 };
        Assert.That(SnapshotTests.HashResult(tess, mode), Is.EqualTo(SnapshotTests.HashResult(fresh, mode)));

        // The default ownership contract still returns exactly-sized arrays.
        tess.ReuseOutputBuffers = false;
        tess.AddContour(small);
        tess.Tessellate();
        Assert.That(tess.Vertices.Length, Is.EqualTo(tess.VertexCount));
        Assert.That(tess.Elements.Length, Is.EqualTo(tess.ElementCount * 3));
    }
}
