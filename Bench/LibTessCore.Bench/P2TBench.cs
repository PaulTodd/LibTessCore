// Poly2Tri leg of the benchmark.
// Semantics match the repo's historical comparison: each contour becomes an
// independent Poly2Tri.Polygon (no hole pairing), triangulated once per shape.
// Poly2Tri mutates its polygon objects during triangulation, so each pass must
// rebuild them from raw coordinates - that construction is part of the
// measured cost, exactly as in the original benchmark.
//
// Capability note: Poly2Tri is a constrained Delaunay triangulator for clean
// simple polygons. It has no winding rules and does not resolve
// self-intersections - on such inputs it may throw or silently produce
// as-drawn output. Compare it against the "fresh1"/"reuse1" modes of the
// other legs (EvenOdd, one triangulation per shape).
using System;
using System.Collections.Generic;

namespace Bench
{
    public static class P2TBench
    {
        static int TriangulateShape(BenchShape shape)
        {
            var set = new Poly2Tri.PolygonSet();
            foreach (var (xyz, _) in shape.Contours)
            {
                var pts = new List<Poly2Tri.PolygonPoint>(xyz.Length / 3);
                for (int i = 0; i < xyz.Length; i += 3)
                    pts.Add(new Poly2Tri.PolygonPoint(xyz[i], xyz[i + 1]));
                set.Add(new Poly2Tri.Polygon(pts));
            }
            Poly2Tri.P2T.Triangulate(set);
            int triangles = 0;
            foreach (var poly in set.Polygons)
                triangles += poly.Triangles.Count;
            return triangles;
        }

        static int _triangles;

        public static void Run(int reps)
        {
            var shapes = BenchData.Load();

            // Probe which shapes Poly2Tri can handle at all.
            var usable = new List<BenchShape>();
            var failures = new List<string>();
            foreach (var shape in shapes)
            {
                try
                {
                    TriangulateShape(shape);
                    usable.Add(shape);
                }
                catch (Exception ex)
                {
                    failures.Add($"{shape.Name} ({ex.GetType().Name})");
                }
            }

            ulong Pass()
            {
                _triangles = 0;
                foreach (var shape in usable)
                    _triangles += TriangulateShape(shape);
                return 0; // no cross-library hash for Poly2Tri
            }

            Reporter.Measure("p2t", "single", reps, Pass, () => _triangles, "");
            if (failures.Count > 0)
            {
                Console.WriteLine($"p2t     skipped {failures.Count}/{shapes.Count} shapes: {string.Join(", ", failures)}");
            }
        }
    }
}
