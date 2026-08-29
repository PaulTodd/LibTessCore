// Neutral shape data and result reporting for the three-way benchmark.
// Because LibTessCore and the legacy LibTessDotNet package use different
// assembly names AND namespaces, one executable can reference both directly —
// each runner converts these neutral shapes to its own native input types
// once, up front.
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Bench
{
    public sealed class BenchShape
    {
        public string Name;
        public (float[] xyz, int orientation)[] Contours; // xyz triplets per contour
    }

    public static class BenchData
    {
        public static List<BenchShape> Load()
        {
            var shapes = new List<BenchShape>();
            foreach (var asset in new LibTessCore.Tests.DataLoader().Assets)
            {
                var contours = new List<(float[], int)>();
                foreach (var poly in asset.Polygons)
                {
                    var xyz = new float[poly.Count * 3];
                    for (int i = 0; i < poly.Count; i++)
                    {
                        xyz[i * 3] = poly[i].X;
                        xyz[i * 3 + 1] = poly[i].Y;
                        xyz[i * 3 + 2] = poly[i].Z;
                    }
                    contours.Add((xyz, (int)poly.Orientation));
                }
                shapes.Add(new BenchShape { Name = asset.Name, Contours = contours.ToArray() });
            }
            return shapes;
        }
    }

    /// <summary>Shared measurement loop: repeated timed passes + allocation and GC probes.</summary>
    public static class Reporter
    {
        public static void Measure(string label, string mode, int reps, Func<ulong> pass,
            Func<int> triangles, string suffix)
        {
            // Warmup + correctness hash
            ulong hash = pass();
            pass();

            var times = new List<double>();
            for (int r = 0; r < reps; r++)
            {
                var sw = Stopwatch.StartNew();
                pass();
                sw.Stop();
                times.Add(sw.Elapsed.TotalMilliseconds);
            }
            times.Sort();

            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            pass();
            long allocPerPass = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

            int gc0 = GC.CollectionCount(0);
            for (int r = 0; r < 10; r++) pass();
            int gen0Per10 = GC.CollectionCount(0) - gc0;

            string hashText = hash == 0 ? "" : $"hash={hash:X16}  ";
            Console.WriteLine($"{label,-7} {mode,-6} median={times[times.Count / 2],8:F2}ms  min={times[0],8:F2}ms  " +
                $"alloc/pass={allocPerPass / 1024.0 / 1024.0,6:F2}MB  gen0/10pass={gen0Per10,3}  {hashText}tris={triangles()}{suffix}");
        }

        /// <summary>Give each leg a clean GC slate so interleaved runs don't bleed into each other.</summary>
        public static void Settle()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }
}
