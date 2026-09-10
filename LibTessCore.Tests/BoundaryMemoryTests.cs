using System;
using System.Reflection;
using NUnit.Framework;
#if DOUBLE
using LibTessCore.Double;
#else
using LibTessCore;
#endif

namespace LibTessCore.Tests
{
    [TestFixture]
    public class BoundaryMemoryTests
    {
        static Mesh GetMesh(Tess tess) => (Mesh)typeof(Tess)
            .GetField("_mesh", BindingFlags.NonPublic | BindingFlags.Instance)
            .GetValue(tess);

        static ContourVertex[] Circle(int count)
        {
            var vertices = new ContourVertex[count];
            for (int i = 0; i < count; i++)
            {
                double angle = 2 * Math.PI * i / count;
                vertices[i].Position = new Vec3((float)Math.Cos(angle) * 100, (float)Math.Sin(angle) * 100, 0);
            }
            return vertices;
        }

        [Test]
        public void LargeBoundaryContour_KeepsSmallFaceArena_AndPreservesEveryVertex()
        {
            const int count = 10000;
            var contour = Circle(count);
            var tess = new Tess();
            var mesh = GetMesh(tess);

            for (int round = 0; round < 2; round++)
            {
                tess.AddContour(contour);
                Assert.That(mesh._faces.Length, Is.LessThanOrEqualTo(64), "contour construction reserved triangle faces");
                tess.Tessellate(elementType: ElementType.BoundaryContours, normal: new Vec3(0, 0, 1));

                Assert.That(mesh._faces.Length, Is.LessThanOrEqualTo(64), "boundary output retained unnecessary triangle faces");
                Assert.That(tess.ElementCount, Is.EqualTo(1));
                Assert.That(tess.VertexCount, Is.EqualTo(count));
                Assert.That(tess.Elements, Is.EqualTo(new[] { 0, count }));

                // The boundary can start at any vertex, but its coordinates,
                // winding and cyclic order must remain exactly those supplied.
                var first = tess.Vertices[0].Position;
                int start = Array.FindIndex(contour, v => v.Position.X == first.X && v.Position.Y == first.Y);
                Assert.That(start, Is.GreaterThanOrEqualTo(0));
                var expected = new ContourVertex[count];
                for (int i = 0; i < count; i++)
                {
                    expected[i] = contour[(start + i) % count];
                }
                Assert.That(tess.Vertices, Is.EqualTo(expected));
            }
        }

        [Test]
        public void TriangulationReservation_ReusesFreedFaces()
        {
            var tess = new Tess();
            tess.AddContour(Circle(400));
            var mesh = GetMesh(tess);

            // Simulate sweep work that allocated temporary faces and then
            // merged them away. Those records remain available to triangulate
            // the surviving contour and must count toward reserved capacity.
            var temporaryEdges = new int[128];
            for (int i = 0; i < temporaryEdges.Length; i++)
            {
                temporaryEdges[i] = mesh.MakeEdge();
            }
            foreach (int edge in temporaryEdges)
            {
                mesh.Delete(edge);
            }
            mesh.F(mesh.F(Mesh.FHead)._next)._inside = true;

            mesh.EnsureTessellationFaceCapacity();

            Assert.That(mesh._faces.Length, Is.InRange(400, 512),
                "free face records should satisfy part of the triangulation reservation");
            var reserved = mesh._faces;
            tess.Tessellate();
            Assert.That(tess.VertexCount, Is.EqualTo(400));
            Assert.That(tess.ElementCount, Is.EqualTo(398));
            Assert.That(mesh._faces, Is.SameAs(reserved), "reserved faces should cover the completed triangulation");
        }
    }
}
