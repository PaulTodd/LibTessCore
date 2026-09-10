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
    [TestFixture]
    public class PriorityQueueTests
    {
        static int AddVertex(Mesh mesh, Real s)
        {
            int vertex = mesh.NewTempVertex();
            mesh.ST(vertex) = new StRec { _s = s, _t = 0 };
            return vertex;
        }

        [Test]
        public void SortedHandles_RemoveSpecificDuplicates_AndMergeHeapEvents_AfterReuse()
        {
            var mesh = new Mesh();
            mesh.Init();
            var queue = new PriorityQueue(mesh, 0);

            for (int round = 0; round < 2; ++round)
            {
                if (round != 0)
                {
                    queue.Reset(48);
                }

                // Each coordinate has two distinct vertices. Scramble input
                // order so a handle based on its pre-sort slot removes the
                // wrong vertex, including for the equal-coordinate pairs.
                var vertices = new int[48];
                for (int i = 0; i < vertices.Length; ++i)
                {
                    vertices[i] = AddVertex(mesh, i / 2);
                }
                for (int i = 0; i < vertices.Length; ++i)
                {
                    queue.AddInitial(vertices[(i * 17 + round) % vertices.Length]);
                }
                queue.Init();

                for (int i = 0; i < vertices.Length; i += 2)
                {
                    int handle = mesh.V(vertices[i])._pqHandle;
                    Assert.That(handle, Is.LessThan(0));
                    queue.Remove(handle);
                }
                // Remove both ends and an interior slot of the sorted batch.
                queue.Remove(mesh.V(vertices[1])._pqHandle);
                queue.Remove(mesh.V(vertices[23])._pqHandle);
                queue.Remove(mesh.V(vertices[47])._pqHandle);

                int before = AddVertex(mesh, -1);
                int tied = AddVertex(mesh, 5);
                int after = AddVertex(mesh, 50);
                queue.Insert(after);
                queue.Insert(tied);
                queue.Insert(before);
                int removedHeapVertex = AddVertex(mesh, 3);
                int heapHandle = queue.Insert(removedHeapVertex);
                Assert.That(heapHandle, Is.GreaterThan(0));
                queue.Remove(heapHandle);

                var expected = new List<int> { before };
                for (int s = 1; s < 23; ++s)
                {
                    if (s == 11)
                    {
                        continue;
                    }
                    if (s == 5)
                    {
                        // Intersections from the heap win coordinate ties.
                        expected.Add(tied);
                    }
                    expected.Add(vertices[2 * s + 1]);
                }
                expected.Add(after);

                foreach (int vertex in expected)
                {
                    Assert.That(queue.Minimum(), Is.EqualTo(vertex), "round " + round);
                    Assert.That(queue.ExtractMin(), Is.EqualTo(vertex), "round " + round);
                }
                Assert.That(queue.Empty, Is.True);
                Assert.That(queue.Minimum(), Is.EqualTo(Mesh.Nil));
                Assert.That(queue.ExtractMin(), Is.EqualTo(Mesh.Nil));
            }
        }

        [Test]
        public void Reset_WithGraduallyGrowingInputs_AllocatesLinearSpace()
        {
            var mesh = new Mesh();
            var queue = new PriorityQueue(mesh, 0);
            queue.Reset(0);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int size = 1; size <= 1024; ++size)
            {
                queue.Reset(size);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            // Geometric growth needs only a few multiples of the final 4 KB
            // payload. Allocating each exact size would exceed 2 MB.
            Assert.That(allocated, Is.LessThan(32 * 1024));
            queue.Init();
            Assert.That(queue.Empty, Is.True);
            Assert.That(queue.Minimum(), Is.EqualTo(Mesh.Nil));
            Assert.That(queue.ExtractMin(), Is.EqualTo(Mesh.Nil));
        }
    }
}
