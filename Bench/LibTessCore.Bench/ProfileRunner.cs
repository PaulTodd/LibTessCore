// Per-shape, per-winding timing for the local build against the legacy
// LibTessDotNet package. Used to find which inputs (if any) hit a pathological
// path, rather than only seeing the aggregate suite number.
using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Bench
{
    public static class ProfileRunner
    {
        // Mirror of NugetRunner.ToLegacy: the legacy package applies the two
        // orientation labels inverted, so swap them to make the same request.
        static LibTessDotNet.ContourOrientation ToLegacy(int orientation) => orientation switch
        {
            1 => LibTessDotNet.ContourOrientation.CounterClockwise,
            2 => LibTessDotNet.ContourOrientation.Clockwise,
            _ => LibTessDotNet.ContourOrientation.Original,
        };

        public static void Run(int reps)
        {
            var shapes = BenchData.Load();

            var local = new List<(string name, LibTessCore.ContourVertex[] verts, LibTessCore.ContourOrientation o)[]>();
            var legacy = new List<(string name, LibTessDotNet.ContourVertex[] verts, LibTessDotNet.ContourOrientation o)[]>();

            foreach (var shape in shapes)
            {
                var l = new List<(string, LibTessCore.ContourVertex[], LibTessCore.ContourOrientation)>();
                var n = new List<(string, LibTessDotNet.ContourVertex[], LibTessDotNet.ContourOrientation)>();
                foreach (var (xyz, orientation) in shape.Contours)
                {
                    int count = xyz.Length / 3;
                    var lv = new LibTessCore.ContourVertex[count];
                    var nv = new LibTessDotNet.ContourVertex[count];
                    for (int i = 0; i < count; i++)
                    {
                        lv[i].Position = new LibTessCore.Vec3(xyz[i * 3], xyz[i * 3 + 1], xyz[i * 3 + 2]);
                        nv[i].Position = new LibTessDotNet.Vec3(xyz[i * 3], xyz[i * 3 + 1], xyz[i * 3 + 2]);
                    }
                    l.Add((shape.Name, lv, (LibTessCore.ContourOrientation)orientation));
                    n.Add((shape.Name, nv, ToLegacy(orientation)));
                }
                local.Add(l.ToArray());
                legacy.Add(n.ToArray());
            }

            var windings = (LibTessCore.WindingRule[])Enum.GetValues(typeof(LibTessCore.WindingRule));

            double LocalMs(int s, LibTessCore.WindingRule w)
            {
                var tess = new LibTessCore.Tess();
                foreach (var (_, v, o) in local[s]) tess.AddContour(v, o);
                tess.Tessellate(w, LibTessCore.ElementType.Polygons, 3);   // warm
                var sw = Stopwatch.StartNew();
                for (int r = 0; r < reps; r++)
                {
                    var t = new LibTessCore.Tess();
                    foreach (var (_, v, o) in local[s]) t.AddContour(v, o);
                    t.Tessellate(w, LibTessCore.ElementType.Polygons, 3);
                }
                sw.Stop();
                return sw.Elapsed.TotalMilliseconds / reps;
            }

            double LegacyMs(int s, LibTessDotNet.WindingRule w)
            {
                var tess = new LibTessDotNet.Tess();
                foreach (var (_, v, o) in legacy[s]) tess.AddContour(v, o);
                tess.Tessellate(w, LibTessDotNet.ElementType.Polygons, 3);  // warm
                var sw = Stopwatch.StartNew();
                for (int r = 0; r < reps; r++)
                {
                    var t = new LibTessDotNet.Tess();
                    foreach (var (_, v, o) in legacy[s]) t.AddContour(v, o);
                    t.Tessellate(w, LibTessDotNet.ElementType.Polygons, 3);
                }
                sw.Stop();
                return sw.Elapsed.TotalMilliseconds / reps;
            }

            Console.WriteLine($"{"shape",-18} {"winding",-12} {"local ms",10} {"legacy ms",10} {"ratio",8}");
            double totL = 0, totN = 0;
            for (int s = 0; s < shapes.Count; s++)
            {
                foreach (var w in windings)
                {
                    double lms = LocalMs(s, w);
                    double nms = LegacyMs(s, (LibTessDotNet.WindingRule)w);
                    totL += lms; totN += nms;
                    string flag = lms > nms * 2 ? "  <-- SLOW" : "";
                    Console.WriteLine($"{shapes[s].Name,-18} {w,-12} {lms,10:F3} {nms,10:F3} {lms / nms,8:F2}x{flag}");
                }
            }
            Console.WriteLine();
            Console.WriteLine($"{"TOTAL",-18} {"",-12} {totL,10:F2} {totN,10:F2} {totL / totN,8:F2}x");
        }
    }
}
