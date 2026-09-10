// Benchmark leg for the published legacy LibTessDotNet NuGet package.
// NOTE: mirror image of LocalRunner.cs — keep the two in sync.
using System;
using System.Collections.Generic;
using LibTessDotNet;

namespace Bench
{
    public static class NugetRunner
    {
        static readonly WindingRule[] AllWindings = (WindingRule[])Enum.GetValues(typeof(WindingRule));

        sealed class NativeShape
        {
            public (ContourVertex[] verts, ContourOrientation orientation)[] Contours;
        }


        // LibTessCore uses the standard Cartesian convention (positive shoelace
        // area = CCW); the legacy package applies the two labels inverted. Swap
        // them here so both legs make the same GEOMETRIC request and stay
        // output-comparable.
        static ContourOrientation ToLegacy(int orientation) => orientation switch
        {
            1 => ContourOrientation.CounterClockwise,
            2 => ContourOrientation.Clockwise,
            _ => ContourOrientation.Original,
        };

        static List<NativeShape> Convert(List<BenchShape> shapes)
        {
            var result = new List<NativeShape>();
            foreach (var shape in shapes)
            {
                var contours = new List<(ContourVertex[], ContourOrientation)>();
                foreach (var (xyz, orientation) in shape.Contours)
                {
                    var verts = new ContourVertex[xyz.Length / 3];
                    for (int i = 0; i < verts.Length; i++)
                        verts[i].Position = new Vec3(xyz[i * 3], xyz[i * 3 + 1], xyz[i * 3 + 2]);
                    contours.Add((verts, ToLegacy(orientation)));
                }
                result.Add(new NativeShape { Contours = contours.ToArray() });
            }
            return result;
        }

        static int _triangles;

        /// <summary>
        /// Modes: "fresh"/"reuse" run all five winding rules per shape;
        /// "fresh1"/"reuse1" run EvenOdd only (comparable to Poly2Tri).
        /// "reuse*" recycles one Tess instance.
        /// </summary>
        public static ulong Run(string mode, int reps)
        {
            var shapes = Convert(BenchData.Load());
            var windings = mode.EndsWith("1") ? new[] { WindingRule.EvenOdd } : AllWindings;
            var shared = mode.StartsWith("reuse") ? new Tess() : null;

            ulong Pass()
            {
                _triangles = 0;
                // FNV-1a over all output indices+counts: proves both libraries
                // produce the same triangulations.
                ulong hash = 14695981039346656037UL;
                void Mix(int v) { hash = (hash ^ (uint)v) * 1099511628211UL; }

                foreach (var shape in shapes)
                {
                    foreach (var winding in windings)
                    {
                        var tess = shared ?? new Tess();
                        foreach (var (verts, orientation) in shape.Contours)
                            tess.AddContour(verts, orientation);
                        tess.Tessellate(winding, ElementType.Polygons, 3);
                        _triangles += tess.ElementCount;
                        Mix(tess.ElementCount);
                        Mix(tess.VertexCount);
                        var elements = tess.Elements;
                        for (int i = 0; i < tess.ElementCount * 3; i++) Mix(elements[i]);
                        // Coordinates too, bitwise — mirror of LocalRunner.
                        var vertices = tess.Vertices;
                        for (int i = 0; i < tess.VertexCount; i++)
                        {
                            Mix(BitConverter.SingleToInt32Bits(vertices[i].Position.X));
                            Mix(BitConverter.SingleToInt32Bits(vertices[i].Position.Y));
                            Mix(BitConverter.SingleToInt32Bits(vertices[i].Position.Z));
                        }
                    }
                }
                return hash;
            }

            var asm = typeof(Tess).Assembly.GetName();
            return Reporter.Measure("nuget", mode, reps, Pass, () => _triangles, $"  ({asm.Name} v{asm.Version})");
        }
    }
}
