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
        public static ulong Measure(string label, string mode, int reps, Func<ulong> pass,
            Func<int> triangles, string suffix)
        {
            if (reps < 1) throw new ArgumentOutOfRangeException(nameof(reps));
            // Warmup + correctness hash. Every subsequent pass must reproduce
            // it exactly (indices AND coordinates) — a leg whose output drifts
            // between passes is broken, and a silently different result would
            // otherwise be reported as a timing.
            ulong hash = pass();
            void Check(ulong h)
            {
                if (hash != 0 && h != hash)
                {
                    throw new InvalidOperationException(
                        $"{label} {mode}: pass produced {h:X16} but warm-up produced {hash:X16} — output changed between passes");
                }
            }
            Check(pass());

            var times = new List<double>();
            for (int r = 0; r < reps; r++)
            {
                var sw = Stopwatch.StartNew();
                ulong h = pass();
                sw.Stop();
                Check(h);
                times.Add(sw.Elapsed.TotalMilliseconds);
            }
            times.Sort();

            long allocBefore = GC.GetAllocatedBytesForCurrentThread();
            Check(pass());
            long allocPerPass = GC.GetAllocatedBytesForCurrentThread() - allocBefore;

            int gc0 = GC.CollectionCount(0);
            for (int r = 0; r < 10; r++) Check(pass());
            int gen0Per10 = GC.CollectionCount(0) - gc0;

            string hashText = hash == 0 ? "" : $"hash={hash:X16}  ";
            Console.WriteLine($"{label,-7} {mode,-9} median={times[times.Count / 2],8:F2}ms  min={times[0],8:F2}ms  " +
                $"alloc/pass={allocPerPass,10}B  gen0/10pass={gen0Per10,3}  " +
                $"{hashText}tris={triangles()}{suffix}");
            return hash;
        }

        public static void CheckFreshHashes(ulong local, ulong legacy)
        {
            if (local != legacy)
                throw new InvalidOperationException($"Fresh output differs: local={local:X16}, legacy={legacy:X16}");
        }

        /// <summary>Collect unreachable objects between legs; this does not isolate process memory.</summary>
        public static void Settle()
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
    }
}
