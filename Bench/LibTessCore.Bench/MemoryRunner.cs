using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using LibTessCore;

namespace Bench
{
    /// <summary>Local retained array capacity, measured outside tessellation and allocation timing.</summary>
    public static class MemoryRunner
    {
        const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        static readonly MethodInfo ElementSizeMethod = typeof(MemoryRunner)
            .GetMethod(nameof(ElementSize), BindingFlags.Static | BindingFlags.NonPublic);

        static int ElementSize<T>() => Unsafe.SizeOf<T>();

        // Count array-element storage using the actual managed element size, including
        // references and struct padding. Do not count object/array headers or follow
        // user payloads. Reference tracking handles Mesh and Tess back-references.
        public static long RetainedBufferBytes(Tess tess)
        {
            var visited = new HashSet<object>(ReferenceEqualityComparer.Instance);
            long Visit(object value)
            {
                if (value == null || !visited.Add(value)) return 0;
                if (value is Array array)
                {
                    int elementSize = (int)ElementSizeMethod
                        .MakeGenericMethod(array.GetType().GetElementType()).Invoke(null, null);
                    return checked(array.LongLength * elementSize);
                }
                if (value.GetType().Assembly != typeof(Tess).Assembly || value is Delegate)
                    return 0;

                long bytes = 0;
                foreach (var field in value.GetType().GetFields(InstanceFields))
                    if (!field.FieldType.IsValueType)
                        bytes = checked(bytes + Visit(field.GetValue(value)));
                return bytes;
            }
            return Visit(tess);
        }

        public static ContourVertex[][] CreateStrips(int count)
        {
            var strips = new ContourVertex[count][];
            for (int i = 0; i < count; i++)
            {
                float x = i * 0.0001f, y = i * 2;
                strips[i] = new[]
                {
                    new ContourVertex(new Vec3(x, y, 0)),
                    new ContourVertex(new Vec3(1000 + x, y, 0)),
                    new ContourVertex(new Vec3(1000 + x, y + 1, 0)),
                    new ContourVertex(new Vec3(x, y + 1, 0)),
                };
            }
            return strips;
        }

        public static void Run()
        {
            Console.WriteLine("=== Local retained buffer capacity: array elements only; excludes headers and user payloads ===");
            var strips = CreateStrips(16000);
            var tess = new Tess { ReuseOutputBuffers = true };
            void Report(string stage) => Console.WriteLine(
                $"memory {stage,-12} retained-buffer-bytes={RetainedBufferBytes(tess),10}B  vertices={tess.VertexCount}  tris={tess.ElementCount}");

            Report("new");
            foreach (var strip in strips) tess.AddContour(strip);
            tess.Tessellate();
            if (tess.ElementCount != strips.Length * 2)
                throw new InvalidOperationException("The strip probe produced an unexpected triangle count.");
            Report("large");

            tess.AddContour(strips[0]);
            tess.Tessellate();
            if (tess.ElementCount != 2)
                throw new InvalidOperationException("The small probe produced an unexpected triangle count.");
            Report("small");
            tess.Reset();
            Report("reset");
            tess.TrimExcess();
            Report("trimmed");
            if (RetainedBufferBytes(tess) != 0)
                throw new InvalidOperationException("TrimExcess retained nonempty array storage.");
        }
    }
}
