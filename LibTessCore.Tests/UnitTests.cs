using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.IO;
using NUnit.Framework;
using System.Reflection;
#if DOUBLE
using LibTessCore.Double;
#else
using LibTessCore;
#endif

namespace LibTessCore.Tests
{
    [TestFixture]
    public class UnitTests
    {
        static DataLoader _loader = new DataLoader();

        public struct TestCaseData
        {
            public DataLoader.Asset Asset;
            public WindingRule Winding;
            public int ElementSize;

            public override string ToString()
            {
                return string.Format("{0}, {1}, {2}", Winding, Asset.Name, ElementSize);
            }
        }

        public class TestData
        {
            public int ElementSize;
            public int[] Indices;
        }

        public bool OutputTestData = false;
        public static string TestDataPath = FindTestDataPath();

        static string FindTestDataPath()
        {
            // Walk up from the binary folder to the repository so "gentestdat"
            // works regardless of the working directory.
            var dir = AppContext.BaseDirectory;
            while (dir != null)
            {
                var candidate = Path.Combine(dir, "LibTessCore.Tests", "TestData");
                if (Directory.Exists(candidate))
                {
                    return candidate;
                }
                dir = Path.GetDirectoryName(dir);
            }
            return Path.Combine("..", "..", "LibTessCore.Tests", "TestData");
        }


        [Test]
        public void Tesselate_WithSingleTriangle_ProducesSameTriangle()
        {
            string data = "0,0,0\n0,1,0\n1,1,0";
            var indices = new List<int>();
            var expectedIndices = new int[] { 0, 1, 2 };
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(data)))
            {
                var pset = DataLoader.LoadDat(stream);
                var tess = new Tess();

                PolyConvert.ToTess(pset, tess);
                tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3);

                indices.Clear();
                for (int i = 0; i < tess.ElementCount; i++)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        int index = tess.Elements[i * 3 + j];
                        indices.Add(index);
                    }
                }

                Assert.That(indices.ToArray(), Is.EqualTo(expectedIndices));
            }
        }

        [Test]
        // From https://github.com/memononen/libtess2/issues/14
        public void Tesselate_WithThinQuad_DoesNotCrash()
        {
            string data = "9.5,7.5,-0.5\n9.5,2,-0.5\n9.5,2,-0.4999999701976776123\n9.5,7.5,-0.4999999701976776123";
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(data)))
            {
                var pset = DataLoader.LoadDat(stream);
                var tess = new Tess();
                PolyConvert.ToTess(pset, tess);
                tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3);
            }
        }

        [Test]
        // From https://github.com/speps/LibTessDotNet/issues/1
        public void Tesselate_WithIssue1Quad_ReturnsSameResultAsLibtess2()
        {
            string data = "50,50\n300,50\n300,200\n50,200";
            var indices = new List<int>();
            var expectedIndices = new int[] { 0, 1, 2, 1, 0, 3 };
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(data)))
            {
                var pset = DataLoader.LoadDat(stream);
                var tess = new Tess();
                PolyConvert.ToTess(pset, tess);
                tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3);
                indices.Clear();
                for (int i = 0; i < tess.ElementCount; i++)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        int index = tess.Elements[i * 3 + j];
                        indices.Add(index);
                    }
                }
                Assert.That(indices.ToArray(), Is.EqualTo(expectedIndices));
            }
        }

        [Test]
        // From https://github.com/speps/LibTessDotNet/issues/1
        public void Tesselate_WithNoEmptyPolygonsTrue_RemovesEmptyPolygons()
        {
            string data = "2,0,4\n2,0,2\n4,0,2\n4,0,0\n0,0,0\n0,0,4";
            var indices = new List<int>();
            var expectedIndices = new int[] { 0, 1, 2, 2, 3, 4, 3, 1, 5 };
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(data)))
            {
                var pset = DataLoader.LoadDat(stream);
                var tess = new Tess();
                PolyConvert.ToTess(pset, tess);
                tess.NoEmptyPolygons = true;
                tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3);
                indices.Clear();
                for (int i = 0; i < tess.ElementCount; i++)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        int index = tess.Elements[i * 3 + j];
                        indices.Add(index);
                    }
                }
                Assert.That(indices.ToArray(), Is.EqualTo(expectedIndices));
            }
        }

        [Test]
        public void Tesselate_CalledTwiceOnSameInstance_DoesNotCrash()
        {
            string data = "0,0,0\n0,1,0\n1,1,0";
            var indices = new List<int>();
            var expectedIndices = new int[] { 0, 1, 2 };
            using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(data)))
            {
                var pset = DataLoader.LoadDat(stream);
                var tess = new Tess();

                // Call once
                PolyConvert.ToTess(pset, tess);
                tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3);

                indices.Clear();
                for (int i = 0; i < tess.ElementCount; i++)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        int index = tess.Elements[i * 3 + j];
                        indices.Add(index);
                    }
                }

                Assert.That(indices.ToArray(), Is.EqualTo(expectedIndices));

                // Call twice
                PolyConvert.ToTess(pset, tess);
                tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3);

                indices.Clear();
                for (int i = 0; i < tess.ElementCount; i++)
                {
                    for (int j = 0; j < 3; j++)
                    {
                        int index = tess.Elements[i * 3 + j];
                        indices.Add(index);
                    }
                }

                Assert.That(indices.ToArray(), Is.EqualTo(expectedIndices));
            }
        }

#if !DOUBLE
        // The .testdat index goldens document parity with the original
        // LibTessDotNet float build; the double build's exact baseline is
        // snapshots-double.testdat (see SnapshotTests).
        [Test, TestCaseSource(nameof(GetTestCaseData))]
        public void Tessellate_WithAsset_ReturnsExpectedTriangulation(TestCaseData data)
        {
            var pset = data.Asset.Polygons;
            var tess = new Tess();
            PolyConvert.ToTess(pset, tess);
            tess.Tessellate(data.Winding, ElementType.Polygons, data.ElementSize);

            var resourceName = Assembly.GetExecutingAssembly().GetName().Name + ".TestData." + data.Asset.Name + ".testdat";
            var testData = ParseTestData(data.Winding, data.ElementSize, Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName));
            Assert.That(testData, Is.Not.Null);
            Assert.That(data.ElementSize, Is.EqualTo(testData.ElementSize));

            var indices = new List<int>();
            for (int i = 0; i < tess.ElementCount; i++)
            {
                for (int j = 0; j < data.ElementSize; j++)
                {
                    int index = tess.Elements[i * data.ElementSize + j];
                    indices.Add(index);
                }
            }

            Assert.That(indices.ToArray(), Is.EqualTo(testData.Indices));
        }
#endif

        [Test]
        public void ReuseOutputBuffers_OverWholeCorpus_MatchesFreshInstanceExactly()
        {
            // One recycling tessellator is driven over every asset and winding
            // rule and must agree, element for element and vertex for vertex,
            // with a throwaway instance given the same input.
            var shared = new Tess { ReuseOutputBuffers = true };

            foreach (var asset in _loader.Assets)
            {
                foreach (WindingRule winding in Enum.GetValues(typeof(WindingRule)))
                {
                    var expected = new Tess();
                    PolyConvert.ToTess(asset.Polygons, expected);
                    expected.Tessellate(winding, ElementType.Polygons, 3);

                    PolyConvert.ToTess(asset.Polygons, shared);
                    shared.Tessellate(winding, ElementType.Polygons, 3);

                    string where = asset.Name + ", " + winding;
                    Assert.That(shared.ElementCount, Is.EqualTo(expected.ElementCount), where);
                    Assert.That(shared.VertexCount, Is.EqualTo(expected.VertexCount), where);

                    for (int i = 0; i < expected.ElementCount * 3; i++)
                    {
                        Assert.That(shared.Elements[i], Is.EqualTo(expected.Elements[i]), where + ", element " + i);
                    }
                    for (int i = 0; i < expected.VertexCount; i++)
                    {
                        Assert.That(shared.Vertices[i].Position.X, Is.EqualTo(expected.Vertices[i].Position.X), where + ", vertex " + i);
                        Assert.That(shared.Vertices[i].Position.Y, Is.EqualTo(expected.Vertices[i].Position.Y), where + ", vertex " + i);
                        Assert.That(shared.Vertices[i].Data, Is.EqualTo(expected.Vertices[i].Data), where + ", vertex " + i);
                    }
                }
            }
        }

        static void AddSquare(Tess tess, float offset, object data)
        {
            tess.AddContour(new[]
            {
                new ContourVertex(new Vec3(offset, offset, 0), data),
                new ContourVertex(new Vec3(offset + 1, offset, 0), data),
                new ContourVertex(new Vec3(offset + 1, offset + 1, 0), data),
                new ContourVertex(new Vec3(offset, offset + 1, 0), data),
            });
        }

        [Test]
        public void ReuseOutputBuffers_WhenSetKeepsTheSameArrays_AndClearsWhenOff()
        {
            var tess = new Tess { ReuseOutputBuffers = true };

            AddSquare(tess, 0, null);
            tess.Tessellate();
            var firstElements = tess.Elements;
            var firstVertices = tess.Vertices;

            AddSquare(tess, 0, null);
            tess.Tessellate();
            Assert.That(tess.Elements, Is.SameAs(firstElements), "elements array should be recycled");
            Assert.That(tess.Vertices, Is.SameAs(firstVertices), "vertices array should be recycled");

            // The default stays allocate-per-call, so callers holding the old
            // arrays keep seeing their own results.
            var fresh = new Tess();
            AddSquare(fresh, 0, null);
            fresh.Tessellate();
            var freshElements = fresh.Elements;
            AddSquare(fresh, 0, null);
            fresh.Tessellate();
            Assert.That(fresh.Elements, Is.Not.SameAs(freshElements));
        }

        [Test]
        public void ReuseOutputBuffers_AfterSmallerResult_DropsStaleVertexData()
        {
            // A big run followed by a small one leaves slots past VertexCount
            // untouched. They must not keep the previous run's user data alive.
            var tess = new Tess { ReuseOutputBuffers = true };

            var bulky = new object();
            for (int i = 0; i < 12; i++)
            {
                AddSquare(tess, i * 3, bulky);
            }
            tess.Tessellate();
            int bigVertexCount = tess.VertexCount;
            int capacity = tess.Vertices.Length;

            AddSquare(tess, 0, null);
            tess.Tessellate();

            Assert.That(tess.VertexCount, Is.LessThan(bigVertexCount));
            Assert.That(tess.Vertices.Length, Is.EqualTo(capacity), "buffer should have been recycled, not regrown");
            for (int i = tess.VertexCount; i < capacity; i++)
            {
                Assert.That(tess.Vertices[i].Data, Is.Null, "stale data at slot " + i);
            }
        }

        public TestData ParseTestData(WindingRule winding, int elementSize, Stream resourceStream)
        {
            var lines = new List<string>();

            bool found = false;
            using (var stream = new StreamReader(resourceStream))
            {
                string line;
                while ((line = stream.ReadLine()) != null)
                {
                    line = line.Trim();
                    if (found && string.IsNullOrEmpty(line))
                    {
                        break;
                    }
                    if (found)
                    {
                        lines.Add(line);
                    }
                    var parts = line.Split(' ');
                    if (parts.FirstOrDefault() == winding.ToString() && Int32.Parse(parts.LastOrDefault()) == elementSize)
                    {
                        found = true;
                    }
                }
            }
            var indices = new List<int>();
            foreach (var line in lines)
            {
                var parts = line.Split(' ');
                if (parts.Length != elementSize)
                {
                    continue;
                }
                foreach (var part in parts)
                {
                    indices.Add(Int32.Parse(part));
                }
            }
            if (found)
            {
                return new TestData()
                {
                    ElementSize = elementSize,
                    Indices = indices.ToArray()
                };
            }
            return null;
        }

#if !DOUBLE
        [Test, Explicit("Regenerates the golden .testdat files from the current library output. Run with: dotnet test --filter Name~RegenerateGoldenFiles")]
        public void RegenerateGoldenFiles()
        {
            GenerateTestData();
        }
#endif

        public static void GenerateTestData()
        {
            foreach (var asset in _loader.Assets)
            {
                var pset = asset.Polygons;

                var lines = new List<string>();
                var indices = new List<int>();

                foreach (WindingRule winding in Enum.GetValues(typeof(WindingRule)))
                {
                    var tess = new Tess();
                    PolyConvert.ToTess(pset, tess);
                    tess.Tessellate(winding, ElementType.Polygons, 3);

                    lines.Add(string.Format("{0} {1}", winding, 3));
                    for (int i = 0; i < tess.ElementCount; i++)
                    {
                        indices.Clear();
                        for (int j = 0; j < 3; j++)
                        {
                            int index = tess.Elements[i * 3 + j];
                            indices.Add(index);
                        }
                        lines.Add(string.Join(" ", indices));
                    }
                    lines.Add("");
                }

                File.WriteAllLines(Path.Combine(TestDataPath, asset.Name + ".testdat"), lines);
            }
        }

        public static TestCaseData[] GetTestCaseData()
        {
            var data = new List<TestCaseData>();
            foreach (WindingRule winding in Enum.GetValues(typeof(WindingRule)))
            {
                foreach (var asset in _loader.Assets)
                {
                    data.Add(new TestCaseData { Asset = asset, Winding = winding, ElementSize = 3 });
                }
            }
            return data.ToArray();
        }
    }
}
