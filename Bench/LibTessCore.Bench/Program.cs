using System;
// Three-way tessellation benchmark: local LibTessCore build vs the published
// legacy LibTessDotNet package vs Poly2Tri, all in one process over the same
// embedded shape corpus (22 shapes).
//
// Usage:
//   LibTessCore.Bench                 - full interleaved comparison (default)
//   LibTessCore.Bench local  <mode>   - modes: fresh|reuse|reusebuf, suffix 1 for EvenOdd
//   LibTessCore.Bench nuget  <mode>
//   LibTessCore.Bench p2t
//   LibTessCore.Bench memory          - retained local array capacity across job sizes
using Bench;

if (args.Length == 0 || args[0] == "all")
{
    const int reps = 11;
    System.Console.WriteLine("=== Full suite: 22 shapes x 5 winding rules per pass ===");
    for (int round = 1; round <= 3; round++)
    {
        System.Console.WriteLine($"--- round {round} ---");
        Reporter.Settle(); ulong legacy = NugetRunner.Run("fresh", reps);
        Reporter.Settle(); ulong local = LocalRunner.Run("fresh", reps);
        Reporter.CheckFreshHashes(local, legacy);
        Reporter.Settle(); NugetRunner.Run("reuse", reps);
        Reporter.Settle(); LocalRunner.Run("reuse", reps);
        Reporter.Settle(); LocalRunner.Run("reusebuf", reps);
    }
    System.Console.WriteLine();
    System.Console.WriteLine("=== Single winding (EvenOdd), comparable to Poly2Tri ===");
    for (int round = 1; round <= 3; round++)
    {
        System.Console.WriteLine($"--- round {round} ---");
        Reporter.Settle(); P2TBench.Run(reps);
        Reporter.Settle(); ulong local = LocalRunner.Run("fresh1", reps);
        Reporter.Settle(); LocalRunner.Run("reuse1", reps);
        Reporter.Settle(); LocalRunner.Run("reusebuf1", reps);
        Reporter.Settle(); ulong legacy = NugetRunner.Run("fresh1", reps);
        Reporter.CheckFreshHashes(local, legacy);
    }
    System.Console.WriteLine();
    MemoryRunner.Run();
}
else
{
    var leg = args[0];
    var mode = args.Length > 1 ? args[1] : "fresh";
    int reps = args.Length > 2 ? int.Parse(args[2]) : 11;
    if (reps < 1) throw new ArgumentOutOfRangeException(nameof(reps), "Repetitions must be positive.");
    switch (leg)
    {
        case "local": LocalRunner.Run(mode, reps); break;
        case "nuget": NugetRunner.Run(mode, reps); break;
        case "p2t": P2TBench.Run(reps); break;
        case "profile": ProfileRunner.Run(reps); break;
        case "memory": MemoryRunner.Run(); break;
        case "combine":
        {
            // Combine-contract probe: an n-pointed star polygon (connect every
            // second vertex) has ~n self-intersections, so the combine path
            // dominates. Legacy contract allocates two arrays per intersection;
            // the CombineFunc contract allocates nothing.
            const int n = 2001;
            var star = new LibTessCore.ContourVertex[n];
            var payload = new object();
            for (int i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * (i * 2 % n) / n;
                star[i].Position = new LibTessCore.Vec3((float)Math.Cos(a) * 100, (float)Math.Sin(a) * 100, 0);
                star[i].Data = payload;
            }
            LibTessCore.CombineCallback legacy = (pos, data, weights) => data[0];
            LibTessCore.CombineFunc func = (LibTessCore.Vec3 pos, in LibTessCore.VertexCombineSources src) => src.Data0;

            void Measure(string label, Action<LibTessCore.Tess> pass)
            {
                var tess = new LibTessCore.Tess { ReuseOutputBuffers = true };
                pass(tess); pass(tess); // warm
                var sw = System.Diagnostics.Stopwatch.StartNew();
                for (int r = 0; r < reps; r++) pass(tess);
                sw.Stop();
                long alloc0 = GC.GetAllocatedBytesForCurrentThread();
                pass(tess);
                long alloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
                System.Console.WriteLine($"combine {label,-8} {sw.Elapsed.TotalMilliseconds / reps,9:F3} ms/pass  alloc/pass={alloc,10}B  tris={tess.ElementCount}");
            }
            Measure("legacy", t => { t.AddContour(star); t.Tessellate(LibTessCore.WindingRule.EvenOdd, LibTessCore.ElementType.Polygons, 3, legacy); });
            Measure("func", t => { t.AddContour(star); t.Tessellate(func); });
            break;
        }
        case "regions":
        {
            // Region-count scaling probe: N stacked horizontal strips with
            // staggered left edges keep ~N regions in the sweep dictionary at
            // once, and each strip costs one Dict.Find over all of them --
            // O(N^2) comparator work for the linear scan, O(N log N) for an
            // indexed one. The corpus never exceeds a few hundred concurrent
            // regions; this is where a large CAD/GIS-scale input lives.
            foreach (int n in new[] { 1000, 4000, 16000 })
            {
                var tess = new LibTessCore.Tess { ReuseOutputBuffers = true };
                var strips = MemoryRunner.CreateStrips(n);
                void Pass()
                {
                    foreach (var strip in strips) tess.AddContour(strip);
                    tess.Tessellate();
                }
                Pass(); // warm
                var sw = System.Diagnostics.Stopwatch.StartNew();
                for (int r = 0; r < reps; r++) Pass();
                sw.Stop();
                System.Console.WriteLine($"regions n={n,6}: {sw.Elapsed.TotalMilliseconds / reps,10:F2} ms/pass  tris={tess.ElementCount}");
            }
            break;
        }
        case "merge":
        {
            // Merge-cost probe: a large convex fan is the worst case for
            // MergeConvexFaces, because every triangle is mergeable and face
            // vertex counts keep growing toward polySize.
            foreach (int n in new[] { 500, 2000, 8000 })
            {
                var contour = new LibTessCore.ContourVertex[n];
                for (int i = 0; i < n; i++)
                {
                    double a = 2 * Math.PI * i / n;
                    contour[i].Position = new LibTessCore.Vec3((float)Math.Cos(a) * 100, (float)Math.Sin(a) * 100, 0);
                }
                int polySize = Math.Max(4, n / 8);
                var tess = new LibTessCore.Tess();
                tess.AddContour(contour);
                tess.Tessellate(LibTessCore.WindingRule.EvenOdd, LibTessCore.ElementType.Polygons, polySize); // warm
                var sw = System.Diagnostics.Stopwatch.StartNew();
                for (int r = 0; r < reps; r++)
                {
                    var t = new LibTessCore.Tess();
                    t.AddContour(contour);
                    t.Tessellate(LibTessCore.WindingRule.EvenOdd, LibTessCore.ElementType.Polygons, polySize);
                }
                sw.Stop();
                System.Console.WriteLine($"merge n={n,5} polySize={polySize,4}: {sw.Elapsed.TotalMilliseconds / reps,9:F3} ms/pass");
            }
            break;
        }
        case "seq":
            foreach (var leg2 in mode.Split(','))
            {
                Reporter.Settle();
                if (leg2 == "local") LocalRunner.Run("fresh", reps);
                else if (leg2 == "nuget") NugetRunner.Run("fresh", reps);
            }
            break;
        default: System.Console.WriteLine($"Unknown leg '{leg}'. Use: local | nuget | p2t | profile | merge | combine | regions | memory | seq | all"); break;
    }
}
