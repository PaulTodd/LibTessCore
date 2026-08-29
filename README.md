# LibTessCore

A fast, robust polygon tessellation and triangulation library for modern .NET (`net10.0`).

LibTessCore is the continuation of [LibTessDotNet](https://github.com/speps/LibTessDotNet), rebuilt for
current .NET: the half-edge mesh is stored as index-based struct arenas instead of linked class
instances, so tessellation runs roughly twice as fast as the published LibTessDotNet package,
allocates almost nothing when an instance is reused, and still produces **identical triangulations**
(verified index-for-index against the original across the whole test corpus).

Lineage: SGI GLU `libtess` (Eric Veach, 1994) → [libtess2](https://github.com/memononen/libtess2)
(Mikko Mononen) → [LibTessDotNet](https://github.com/speps/LibTessDotNet) (Remi Gillig) → LibTessCore.

## Features

* Tessellates arbitrary complex polygons
    - self-intersecting contours (see the "star-intersect" test shape)
    - coincident vertices (see "clipper")
    - winding rules: even/odd, non-zero, positive, negative, |winding| >= 2 (see "redbook-winding")
* Custom input
    - per-vertex data payloads (e.g. UV coordinates, colors) with a merge callback for
      vertices created at intersections
    - forced contour orientation (clockwise / counterclockwise, e.g. for GIS data; see "force-winding")
* Choice of output
    - polygons with up to N vertices (N >= 3), triangles being the common case
    - connected polygons with neighbour information
    - boundary contours only (a basic union of the input contours)
* Handles polygons produced by [Clipper](http://www.angusj.com/delphi/clipper.php)
* Single precision (`LibTessCore`) and double precision (`LibTessCore.Double`) builds

## Getting started

Requires the .NET 10 SDK.

```
dotnet build            # library + tests + benchmark (Release: dotnet build -c Release)
dotnet test             # golden-file regression suite: 22 shapes x 5 winding rules + unit tests
```

To regenerate the golden files from the current library output:

```
dotnet test --filter Name~RegenerateGoldenFiles
```

The double-precision assembly builds with the `ReleaseDouble` configuration
(`dotnet build -c ReleaseDouble`) and lives in the `LibTessCore.Double` namespace.

## Example

```csharp
using LibTessCore;

// A five-pointed star drawn as one self-intersecting contour.
var points = new float[] { 0f, 3f, -1.6f, -1.9f, 1.6f, 1.9f, -1.6f, 1.9f, 1.6f, -1.9f };

var contour = new ContourVertex[points.Length / 2];
for (int i = 0; i < contour.Length; i++)
{
    contour[i].Position = new Vec3(points[i * 2], points[i * 2 + 1], 0);
    // contour[i].Data can carry any per-vertex payload; a combine callback
    // passed to Tessellate() merges payloads at intersection points.
}

var tess = new Tess();                 // reuse this instance: repeat runs allocate almost nothing
tess.AddContour(contour);              // ReadOnlySpan<ContourVertex> and IList overloads exist too
tess.Tessellate(WindingRule.EvenOdd, ElementType.Polygons, 3);

for (int i = 0; i < tess.ElementCount; i++)
{
    var a = tess.Vertices[tess.Elements[i * 3 + 0]].Position;
    var b = tess.Vertices[tess.Elements[i * 3 + 1]].Position;
    var c = tess.Vertices[tess.Elements[i * 3 + 2]].Position;
    System.Console.WriteLine($"triangle {i}: ({a.X},{a.Y}) ({b.X},{b.Y}) ({c.X},{c.Y})");
}
```

With `ElementType.BoundaryContours`, `Tess.Elements` instead holds `[startVertexIndex, vertexCount]`
pairs indexing into `Tess.Vertices`.

### Reusing the output buffers

A reused `Tess` recycles all of its internal storage, but `Tessellate` still allocates a fresh
`Elements` and `Vertices` array for every result. Those two arrays are effectively all that is
left of the per-call allocation, so opting into recycling them as well takes a warmed-up
instance to zero steady-state allocation:

```csharp
var tess = new Tess { ReuseOutputBuffers = true };
```

The flag is off by default. With it on, the arrays are kept between calls and only reallocated
when a result needs more room than the last one, which means two things for the calling code:

* **The arrays are no longer sized to the result.** Read exactly `ElementCount` and `VertexCount`
  entries and ignore the tail. The example above is already written this way and needs no change;
  code that reaches for `Vertices.Length`, `Elements.Length`, or `foreach` over either array does.
* **The next `Tessellate` overwrites both arrays in place.** Copy anything you still need first —
  `tess.Vertices.AsSpan(0, tess.VertexCount).ToArray()` — rather than holding the reference.

Vertex slots past `VertexCount` are cleared when a smaller result follows a larger one, so a
`ContourVertex.Data` payload from an earlier run is never left pinned by the tessellator.

## Benchmarks

`Bench\run-bench.cmd` builds and runs an interleaved three-way comparison — LibTessCore, the
published legacy LibTessDotNet 1.1.15 package, and Poly2Tri — over the 22-shape corpus in one
process. Representative results (Windows, .NET 10, medians of interleaved rounds; run it on your
own machine for real numbers):

**Full suite — 22 shapes x 5 winding rules per pass:**

| Library | Time/pass | Allocations/pass |
|---|---|---|
| LibTessCore, reused instance + `ReuseOutputBuffers` | ~160 ms | 0 MB |
| LibTessCore, reused instance | ~160 ms | 1.5 MB |
| LibTessCore, new instance per shape | ~180 ms | 37 MB |
| LibTessDotNet 1.1.15, new instance | ~245 ms | 44 MB |
| LibTessDotNet 1.1.15, reused instance | ~380 ms | 1.5 MB |

**Single winding rule (EvenOdd), one triangulation per shape — the only mode Poly2Tri supports:**

| Library | Time/pass | Allocations/pass |
|---|---|---|
| LibTessCore, reused instance | ~40 ms | 0.5 MB |
| LibTessCore, new instance per shape | ~41 ms | 8.7 MB |
| Poly2Tri | ~46 ms | 9.6 MB |
| LibTessDotNet 1.1.15 | ~55 ms | 10.6 MB |

Notes:

* The benchmark prints a hash of every output index: LibTessCore's output is identical to the
  legacy package's, in both fresh and reused modes. (The legacy package itself returns
  differently-ordered output when an instance is reused — a quirk LibTessCore fixed.)
* Poly2Tri (constrained Delaunay, `Bench\Poly2Tri`, kept with its license for this comparison) only
  handles clean simple polygons: no winding rules, no self-intersection resolution, no hole
  pairing in this historical benchmark setup. LibTessCore does strictly more work per shape.
  Poly2Tri's remaining advantage is triangle quality (fewer slivers), if that matters to you.

## Performance notes

* **Reuse one `Tess` instance** (one per thread). The index arenas are recycled between runs, so
  repeated tessellation allocates almost nothing beyond the output arrays — and it is the fastest
  mode as well.
* Instances are fully independent and single-threaded; parallelize across instances
  (e.g. one `Tess` per `Parallel.For` worker).

## Repository layout

| Path | Contents |
|---|---|
| `LibTessCore` | The library |
| `LibTessCore.Tests` | NUnit regression suite + the `.dat` shape corpus and golden files |
| `Bench` | Three-way benchmark (`run-bench.cmd`) |
| `Build` | NuGet packaging scripts |

## License

SGI FREE SOFTWARE LICENSE B (Version 2.0, Sept. 18, 2008) — see [LICENSE.txt](LICENSE.txt).

## Links

* [libtess2](https://github.com/memononen/libtess2) — Mikko Mononen's cleanup of the original GLU tessellator
* [LibTessDotNet](https://github.com/speps/LibTessDotNet) — Remi Gillig's C# port, the direct ancestor of this library
* [Poly2Tri](http://code.google.com/p/poly2tri/) — constrained Delaunay triangulation library
* [Clipper](http://www.angusj.com/delphi/clipper.php) — polygon clipping library whose output LibTessCore accepts
