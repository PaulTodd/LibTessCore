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
      vertices created at intersections — including an allocation-free `CombineFunc` contract
    - forced contour orientation (clockwise / counterclockwise, e.g. for GIS data; see "force-winding"),
      using the standard Cartesian convention: positive shoelace area over the input X/Y = counterclockwise
* Choice of output
    - polygons with up to N vertices (N >= 3), triangles being the common case
    - connected polygons with neighbour information
    - boundary contours only (a basic union of the input contours)
* Handles polygons produced by [Clipper](http://www.angusj.com/delphi/clipper.php)
* Single precision (`LibTessCore`) and double precision (`LibTessCore.Double`) builds,
  both exercised by the test suite
* Defined behavior everywhere: arguments are validated up front (NaN/infinite coordinates,
  unknown enum values, out-of-range `polySize`, coordinates beyond the sweep's sentinel range),
  results are never null (empty arrays before the first run and for empty input), any exception —
  including one thrown by a combine callback — leaves the instance empty, reusable and free of
  callback references, and `Reset()` / `TrimExcess()` give explicit control over pending input
  and retained memory

> **Migrating from LibTessDotNet?** Two deliberate behavior changes:
> `ContourOrientation.Clockwise`/`CounterClockwise` were applied with the opposite meaning there
> (positive area treated as clockwise); LibTessCore uses the mathematical convention, so swap the
> two values if your data relied on the old behavior. And a reused `Tess` instance produces the
> same output as a fresh one here (the legacy package reorders output when reused).

## Getting started

Requires the .NET 10 SDK.

```
dotnet build            # library + tests + benchmark (Release: dotnet build -c Release)
dotnet test             # exact-output suite: indices, bitwise coordinates, contracts, lifecycle
```

The suite pins the library's output exactly: alongside the classic golden index files, every
corpus shape x winding rule x output mode has a recorded hash covering element counts, every
element slot and the bitwise X/Y/Z of every output vertex (`TestData/snapshots-float.testdat`).
A change that moves a single coordinate fails the suite. To rebaseline after an intentional,
explained output change:

```
dotnet test --filter Name~RegenerateGoldenFiles
dotnet test --filter Name~RegenerateSnapshots
```

The double-precision assembly builds with the `ReleaseDouble` configuration and lives in the
`LibTessCore.Double` namespace. The same test suite runs against it with its own exact baseline
(`snapshots-double.testdat`):

```
dotnet test -c ReleaseDouble
```

Of the 440 baseline cases, 381 are bit-identical between the float and double builds; the 59
that differ are confined to the four corpus shapes whose self-intersections make the generated
vertices precision-dependent.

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
when a result exceeds their capacity. Capacity doubles as needed, so gradually larger results
do not allocate new arrays on every call. This means two things for the calling code:

* **The arrays are no longer sized to the result.** Read exactly `ElementCount` and `VertexCount`
  entries and ignore the tail. The example above is already written this way and needs no change;
  code that reaches for `Vertices.Length`, `Elements.Length`, or `foreach` over either array does.
* **The next `Tessellate` overwrites both arrays in place.** Copy anything you still need first —
  `tess.Vertices.AsSpan(0, tess.VertexCount).ToArray()` — rather than holding the reference.

Vertex slots past `VertexCount` are cleared when a smaller result follows a larger one, so a
`ContourVertex.Data` payload from an earlier run is never left pinned by the tessellator.

### Merging payloads without allocation

Self-intersecting input generates new vertices, and a combine callback decides their payload.
The classic `CombineCallback` receives its four sources as two freshly allocated arrays per
intersection — that contract is kept, allocations and all. The `CombineFunc` overload passes the
same information through a stack-only struct instead:

```csharp
tess.Tessellate((Vec3 position, in VertexCombineSources src) =>
    Blend(src.Data0, src.Weight0, src.Data1, src.Weight1,
          src.Data2, src.Weight2, src.Data3, src.Weight3));
```

With `ReuseOutputBuffers` set and a warmed-up instance, a tessellation through `CombineFunc`
allocates zero bytes even on heavily self-intersecting, payload-carrying input — the test suite
asserts exactly that.

### Lifecycle

* `Reset()` discards contours added since the last tessellation together with the current
  result, keeping internal capacity for reuse.
* `TrimExcess()` additionally releases all internal storage (mesh arenas, sweep structures,
  output arrays) — call it after an atypically large job so the instance stops holding that
  job's high-water memory.
* If `Tessellate` throws — its own validation, or an exception escaping a combine callback —
  the instance resets itself to an empty, reusable state and retains no callback reference.

## Benchmarks

`Bench\run-bench.cmd` builds and runs an interleaved three-way comparison — LibTessCore, the
published legacy LibTessDotNet 1.1.15 package, and Poly2Tri — over the 22-shape corpus in one
process, including both output-buffer reuse modes. It prints allocation counts in exact bytes
per pass. Historical results below are rounded measurements from Windows and .NET 10; run the
benchmark on your machine for current timings and exact allocations.

**Full suite — 22 shapes x 5 winding rules per pass:**

| Library | Time/pass | Allocations/pass (rounded) |
|---|---|---|
| LibTessCore, reused instance + `ReuseOutputBuffers` | ~165 ms | <0.01 MiB |
| LibTessCore, reused instance | ~165 ms | 1.5 MiB |
| LibTessCore, new instance per shape | ~180 ms | 24 MiB |
| LibTessDotNet 1.1.15, new instance | ~245 ms | 44 MiB |
| LibTessDotNet 1.1.15, reused instance | ~390 ms | 1.5 MiB |

**Single winding rule (EvenOdd), one triangulation per shape — the only mode Poly2Tri supports:**

| Library | Time/pass | Allocations/pass (rounded) |
|---|---|---|
| LibTessCore, reused instance + `ReuseOutputBuffers` | ~38 ms | <0.01 MiB |
| LibTessCore, reused instance | ~38 ms | 0.5 MiB |
| LibTessCore, new instance per shape | ~38 ms | 5.9 MiB |
| Poly2Tri | ~45 ms | 9.6 MiB |
| LibTessDotNet 1.1.15 | ~56 ms | 10.6 MiB |

Notes:

* The benchmark hashes every output index **and the bitwise coordinates of every output
  vertex**, verifies every measured pass against its warm-up hash, and cross-checks the two
  libraries automatically in the default `all` run: LibTessCore's output is bit-identical to
  the legacy package's, coordinates included, in fresh mode. (The legacy package returns
  differently-ordered output when an instance is reused — a quirk LibTessCore fixed — so its
  reuse leg hashes differently.)
  Hashing is included in both libraries' timings.
* Allocation counts measure bytes allocated during a warmed-up pass, not memory retained by
  the instance. Rounded results below 0.01 MiB do not establish zero allocation. The previous
  working-set figures have been removed because all legs share one process; collecting garbage
  between legs does not make process working set a per-library measurement.
* `LibTessCore.Bench.exe memory` reports local retained buffer capacity after a large job, a
  small job, `Reset()`, and `TrimExcess()`. This probe also runs at the end of `all`. It reads
  array lengths and managed element sizes outside timed passes, covering mesh, sweep,
  priority-queue and output buffers. Its byte counts exclude object/array headers and user
  payload objects; they are not a total managed-heap or process-memory measurement.
* `LibTessCore.Bench.exe merge` probes polygon merging (`polySize` > 3): a convex fan with
  n=8000 and polySize=1000 merges in ~4.7 ms/pass; the pre-optimization recounting logic took
  ~13.6 ms and grew quadratically.
* `LibTessCore.Bench.exe combine` probes a 2001-intersection star with payloads: the legacy
  combine contract costs ~188 KB of arrays per pass, the `CombineFunc` contract 0 bytes.
* `LibTessCore.Bench.exe regions` probes inputs with many simultaneously active sweep regions
  (stacked strips), where the sweep dictionary's search dominates. Input arrays are prepared
  before timing. The skip-list index keeps
  that search logarithmic: at 16,000 concurrent regions a pass takes ~36 ms against ~854 ms
  for the plain linear scan (23x), while the 22-shape corpus — which never exceeds a few
  hundred concurrent regions — is unaffected and bit-identical.
* Poly2Tri (constrained Delaunay, `Bench\Poly2Tri`, kept with its license for this comparison) only
  handles clean simple polygons: no winding rules, no self-intersection resolution, no hole
  pairing in this historical benchmark setup. LibTessCore does strictly more work per shape.
  Poly2Tri's remaining advantage is triangle quality (fewer slivers), if that matters to you.

## Performance notes

* **Reuse one `Tess` instance** (one per thread). The index arenas are recycled between runs, so
  repeated tessellation allocates almost nothing beyond the output arrays — and it is the fastest
  mode as well. Add `ReuseOutputBuffers = true` and the `CombineFunc` overload and steady-state
  tessellation allocates nothing at all.
* A fresh `Tess` costs nothing until it is used (arenas are allocated lazily and pre-sized from
  each contour's vertex count), and `TrimExcess()` hands a big job's memory back afterwards.
* Inputs with thousands of simultaneously active regions (large CAD/GIS-style unions) stay
  fast: the sweep dictionary is a deterministic skip list, so its search scales with
  log(regions) instead of linearly.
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
