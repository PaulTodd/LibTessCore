/*
** SGI FREE SOFTWARE LICENSE B (Version 2.0, Sept. 18, 2008)
** Copyright (C) 2011 Silicon Graphics, Inc.
** All Rights Reserved.
**
** Permission is hereby granted, free of charge, to any person obtaining a copy
** of this software and associated documentation files (the "Software"), to deal
** in the Software without restriction, including without limitation the rights
** to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies
** of the Software, and to permit persons to whom the Software is furnished to do so,
** subject to the following conditions:
**
** The above copyright notice including the dates of first publication and either this
** permission notice or a reference to http://oss.sgi.com/projects/FreeB/ shall be
** included in all copies or substantial portions of the Software.
**
** THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED,
** INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A
** PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL SILICON GRAPHICS, INC.
** BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,
** TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE
** OR OTHER DEALINGS IN THE SOFTWARE.
**
** Except as contained in this notice, the name of Silicon Graphics, Inc. shall not
** be used in advertising or otherwise to promote the sale, use or other dealings in
** this Software without prior written authorization from Silicon Graphics, Inc.
*/
/*
** Original Author: Eric Veach, July 1994.
** libtess2: Mikko Mononen, http://code.google.com/p/libtess2/.
** LibTessDotNet: Remi Gillig, https://github.com/speps/LibTessDotNet
*/

using System;
using System.Collections.Generic;
using System.Diagnostics;

#if DOUBLE
namespace LibTessCore.Double;
#else
namespace LibTessCore;
#endif

/// <summary>
/// The winding rule determines how the different contours are combined together.
/// See OpenGL Programming Guide (section "Winding Numbers and Winding Rules") for description of the winding rules.
/// http://www.glprogramming.com/red/chapter11.html
/// </summary>
public enum WindingRule
{
    EvenOdd,
    NonZero,
    Positive,
    Negative,
    AbsGeqTwo
}

/// <summary>
/// The element type determines the contents of <see cref="Tess.Elements"/>.
/// </summary>
public enum ElementType
{
    /// <summary>
    /// Each element in <see cref="Tess.Elements"/> is a polygon defined as 'polySize' number of vertex indices.
    /// If a polygon has less than 'polySize' vertices, the remaining indices are stored as <see cref="Tess.Undef"/>.
    /// </summary>
    Polygons,
    /// <summary>
    /// Each element in <see cref="Tess.Elements"/> is polygon defined as 'polySize' number of vertex indices,
    /// followed by 'polySize' indices to neighbour polygons, that is each element is 'polySize' * 2 indices.
    /// If a polygon has less than 'polySize' vertices, the remaining indices are stored as <see cref="Tess.Undef"/>.
    /// If a polygon edge is a boundary, that is, not connected to another polygon, the neighbour index is <see cref="Tess.Undef"/>.
    /// </summary>
    ConnectedPolygons,
    /// <summary>
    /// Each element in <see cref="Tess.Elements"/> is [base index, count] pair defining a range of vertices for a contour.
    /// The first value is index to first vertex in contour and the second value is number of vertices in the contour.
    /// </summary>
    BoundaryContours
}

/// <summary>
/// Forced orientation for an added contour, in the standard Cartesian XY
/// convention: a contour whose signed area (shoelace formula over the input
/// X/Y coordinates) is positive is counterclockwise, negative is clockwise.
/// The decision looks only at the input X/Y values, exactly like
/// <c>SignedArea</c>; Z plays no part even for polygons in another plane.
///
/// Note: LibTessDotNet applied these two labels with the opposite meaning
/// (positive area was treated as clockwise). LibTessCore intentionally
/// corrects this to the mathematical convention, so inputs that relied on the
/// inverted behavior must swap Clockwise and CounterClockwise when migrating.
/// </summary>
public enum ContourOrientation
{
    /// <summary>Keep the orientation of the input vertices.</summary>
    Original,
    /// <summary>Reverse the contour when its XY signed area is positive (CCW).</summary>
    Clockwise,
    /// <summary>Reverse the contour when its XY signed area is negative (CW).</summary>
    CounterClockwise
}

public struct ContourVertex
{
    public Vec3 Position;
    public object? Data;

    public ContourVertex(Vec3 position, object? data = null)
    {
        Position = position;
        Data = data;
    }

    public override readonly string ToString() => $"{Position}, {Data}";
}

/// <summary>
/// Legacy combine contract: allocates one data array and one weight array per
/// intersection. Kept for compatibility; new code should prefer
/// <see cref="CombineFunc"/>, which passes the same information through
/// <see cref="VertexCombineSources"/> without any per-intersection allocation.
/// </summary>
public delegate object? CombineCallback(Vec3 position, object?[] data, Real[] weights);

/// <summary>
/// The four sources of a generated intersection vertex: the payloads of the
/// two intersecting edges' endpoints and the interpolation weight of each.
/// The two weights of each edge sum to 0.5 (each edge contributes half the
/// blend). A ref struct: it is only valid for the duration of the combine
/// call and cannot be stored — copy the values out if they are needed later.
/// </summary>
public readonly ref struct VertexCombineSources
{
    public readonly object? Data0, Data1, Data2, Data3;
    public readonly Real Weight0, Weight1, Weight2, Weight3;

    internal VertexCombineSources(object? d0, object? d1, object? d2, object? d3,
        Real w0, Real w1, Real w2, Real w3)
    {
        Data0 = d0; Data1 = d1; Data2 = d2; Data3 = d3;
        Weight0 = w0; Weight1 = w1; Weight2 = w2; Weight3 = w3;
    }

    /// <summary>Payload of source <paramref name="index"/> (0..3).</summary>
    public object? Data(int index) => index switch
    {
        0 => Data0,
        1 => Data1,
        2 => Data2,
        3 => Data3,
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    /// <summary>Weight of source <paramref name="index"/> (0..3).</summary>
    public Real Weight(int index) => index switch
    {
        0 => Weight0,
        1 => Weight1,
        2 => Weight2,
        3 => Weight3,
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };
}

/// <summary>
/// Allocation-free combine contract: called once per generated intersection
/// vertex with the interpolated position and the four weighted sources, and
/// returns the payload for the new vertex. See
/// <see cref="Tess.Tessellate(CombineFunc, WindingRule, ElementType, int, Vec3)"/>.
/// </summary>
public delegate object? CombineFunc(Vec3 position, in VertexCombineSources sources);

/// <summary>
/// Tessellator, the main class to use.
///
/// The mesh is stored as index-based struct arenas owned by the instance, so
/// tessellating allocates almost nothing after warm-up and reusing one Tess
/// for many polygons recycles all internal storage.
///
/// Thread safety: a Tess instance is single-threaded, but instances are fully
/// independent of each other. To tessellate many polygons in parallel, create
/// one Tess per thread (e.g. inside a Parallel.For body).
/// </summary>
/// <example>
/// // See the Example section of README.md for a full example.
///
/// // Create a new Tess instance:
/// var tess = new Tess();
///
/// // Add a contour:
/// tess.AddContour(contour);
///
/// // Tessellate!
/// tess.Tessellate();
///
/// // Use the tessellated mesh:
/// Vec3 v0 = tess.Vertices[tess.Elements[0]].Position;
/// Vec3 v1 = tess.Vertices[tess.Elements[1]].Position;
/// Vec3 v2 = tess.Vertices[tess.Elements[2]].Position;
/// Console.WriteLine("Triangle: ({0}) ({1}) ({2})", v0, v1, v2);
/// </example>
public partial class Tess
{
    private readonly Mesh _mesh = new Mesh();
    private bool _meshInitialized;
    private Vec3 _normal;
    private Vec3 _sUnit;
    private Vec3 _tUnit;

    private Real _bminX, _bminY, _bmaxX, _bmaxY;

    private WindingRule _windingRule;

    // Created lazily on first tessellation and discarded by TrimExcess and
    // failure recovery; null! keeps the sweep code free of null-forgiveness noise.
    private Dict _dict = null!;
    private PriorityQueue _pq = null!;
    private int _event = Mesh.Nil;

    // The sweep always talks to the allocation-free contract; the legacy
    // delegate is adapted into it (allocating, as it always did) at the call.
    private CombineFunc? _combineFunc;

    // Reserved arena slot used as the search key in ConnectLeftVertex;
    // never enters the dictionary and is never freed.
    private int _scratchRegion = Mesh.Nil;

    private ContourVertex[] _vertices;
    private int _vertexCount;
    private int[] _elements;
    private int _elementCount;

    /// <summary>
    /// The value used to fill indices of incomplete polygons
    /// and to mark boundary edges in <see cref="ElementType.ConnectedPolygons"/> mode.
    /// </summary>
    public const int Undef = ~0;

    public Real SUnitX = 1;
    public Real SUnitY = 0;
#if DOUBLE
    public Real SentinelCoord = 4e150;
#else
    public Real SentinelCoord = 4e30f;
#endif

    /// <summary>
    /// If true, will remove empty (zero area) polygons.
    /// </summary>
    public bool NoEmptyPolygons = false;

    /// <summary>
    /// If true, <see cref="Tessellate"/> keeps the <see cref="Elements"/> and
    /// <see cref="Vertices"/> arrays between calls and only allocates when a
    /// result needs more room than the last one. On a reused instance this
    /// removes most of what is left of the per-call allocation, because those
    /// two arrays are the bulk of it. Capacity grows geometrically to avoid
    /// reallocating on every call when results gradually become larger.
    ///
    /// In exchange the arrays are no longer sized to the result: read exactly
    /// <see cref="ElementCount"/> and <see cref="VertexCount"/> entries and
    /// ignore the tail, and copy anything you still need before tessellating
    /// again, because the next call overwrites both arrays in place.
    ///
    /// Off by default, so callers that hold on to the returned arrays keep
    /// getting a fresh one every time.
    /// </summary>
    public bool ReuseOutputBuffers = false;

    // How many entries of _vertices the previous run filled, so the tail can be
    // cleared when a smaller result follows a larger one. Without this, stale
    // ContourVertex.Data references past VertexCount would pin user objects for
    // as long as the tessellator lives.
    private int _verticesFilled;

    // Whether the previous run actually wrote a non-null payload. Contours
    // carrying no user data are the common case, and there is nothing to pin
    // then, so the tail clear is skipped entirely rather than memsetting the
    // high-water mark on every smaller result that follows.
    private bool _verticesHadData;

    /// <summary>
    /// Normal of the tessellated mesh. The normal is the main axis of sweep that has been used.
    /// </summary>
    public Vec3 Normal => _normal;

    /// <summary>
    /// Vertices of the tessellated mesh. Never null: empty before the first
    /// tessellation, after a no-input call, after <see cref="Reset"/> /
    /// <see cref="TrimExcess"/>, and after a failed call. Only the first
    /// <see cref="VertexCount"/> entries are meaningful; the array can be
    /// longer than that when <see cref="ReuseOutputBuffers"/> is set.
    /// </summary>
    public ContourVertex[] Vertices => _vertices;
    /// <summary>
    /// Number of vertices in the tessellated mesh.
    /// </summary>
    public int VertexCount => _vertexCount;

    /// <summary>
    /// Indices of the tessellated mesh. See <see cref="ElementType"/> for details on data layout.
    /// Never null (see <see cref="Vertices"/>). Only the first <see cref="ElementCount"/>
    /// elements are meaningful; the array can be longer than that when
    /// <see cref="ReuseOutputBuffers"/> is set.
    /// </summary>
    public int[] Elements => _elements;
    /// <summary>
    /// Number of elements in the tessellated mesh.
    /// </summary>
    public int ElementCount => _elementCount;

    public Tess()
    {
        _normal = Vec3.Zero;
        _bminX = _bminY = _bmaxX = _bmaxY = 0;

        _windingRule = WindingRule.EvenOdd;

        _vertices = Array.Empty<ContourVertex>();
        _vertexCount = 0;
        _elements = Array.Empty<int>();
        _elementCount = 0;
    }

    private void ComputeNormal(ref Vec3 norm)
    {
        var m = _mesh;
        int v = m.V(Mesh.VHead)._next;

        // Per-axis extremes tracked in locals (vertex handles, not copies).
        Real minX = m.V(v)._coords.X, minY = m.V(v)._coords.Y, minZ = m.V(v)._coords.Z;
        int minVertX = v, minVertY = v, minVertZ = v;
        Real maxX = m.V(v)._coords.X, maxY = m.V(v)._coords.Y, maxZ = m.V(v)._coords.Z;
        int maxVertX = v, maxVertY = v, maxVertZ = v;

        for (; v != Mesh.VHead; v = m.V(v)._next)
        {
            ref var vc = ref m.V(v)._coords;
            if (vc.X < minX) { minX = vc.X; minVertX = v; }
            if (vc.Y < minY) { minY = vc.Y; minVertY = v; }
            if (vc.Z < minZ) { minZ = vc.Z; minVertZ = v; }
            if (vc.X > maxX) { maxX = vc.X; maxVertX = v; }
            if (vc.Y > maxY) { maxY = vc.Y; maxVertY = v; }
            if (vc.Z > maxZ) { maxZ = vc.Z; maxVertZ = v; }
        }

        // Find two vertices separated by at least 1/sqrt(3) of the maximum
        // distance between any two vertices
        int i = 0;
        if (maxY - minY > maxX - minX) { i = 1; }
        if (maxZ - minZ > (i == 0 ? maxX - minX : maxY - minY)) { i = 2; }
        Real minVal = i == 0 ? minX : i == 1 ? minY : minZ;
        Real maxVal = i == 0 ? maxX : i == 1 ? maxY : maxZ;
        if (minVal >= maxVal)
        {
            // All vertices are the same -- normal doesn't matter
            norm = new Vec3(0, 0, 1);
            return;
        }

        // Look for a third vertex which forms the triangle with maximum area
        // (Length of normal == twice the triangle area)
        Real maxLen2 = 0, tLen2;
        int v1 = i == 0 ? minVertX : i == 1 ? minVertY : minVertZ;
        int v2 = i == 0 ? maxVertX : i == 1 ? maxVertY : maxVertZ;
        Vec3 d1, d2, tNorm;
        Vec3.Sub(ref m.V(v1)._coords, ref m.V(v2)._coords, out d1);
        for (v = m.V(Mesh.VHead)._next; v != Mesh.VHead; v = m.V(v)._next)
        {
            Vec3.Sub(ref m.V(v)._coords, ref m.V(v2)._coords, out d2);
            tNorm.X = d1.Y * d2.Z - d1.Z * d2.Y;
            tNorm.Y = d1.Z * d2.X - d1.X * d2.Z;
            tNorm.Z = d1.X * d2.Y - d1.Y * d2.X;
            tLen2 = tNorm.X*tNorm.X + tNorm.Y*tNorm.Y + tNorm.Z*tNorm.Z;
            if (tLen2 > maxLen2)
            {
                maxLen2 = tLen2;
                norm = tNorm;
            }
        }

        if (maxLen2 <= 0.0f)
        {
            // All points lie on a single line -- any decent normal will do
            norm = Vec3.Zero;
            i = Vec3.LongAxis(ref d1);
            norm[i] = 1;
        }
    }

    private void CheckOrientation()
    {
        var m = _mesh;

        // When we compute the normal automatically, we choose the orientation
        // so that the sum of the signed areas of all contours is non-negative.
        Real area = 0.0f;
        for (int f = m.F(Mesh.FHead)._next; f != Mesh.FHead; f = m.F(f)._next)
        {
            if (m.E(m.F(f)._anEdge)._winding <= 0)
            {
                continue;
            }
            area += m.FaceArea(f);
        }
        if (area < 0.0f)
        {
            // Reverse the orientation by flipping all the t-coordinates
            for (int v = m.V(Mesh.VHead)._next; v != Mesh.VHead; v = m.V(v)._next)
            {
                m.ST(v)._t = -m.ST(v)._t;
            }
            Vec3.Neg(ref _tUnit);

            // The t bounds were collected during projection; negating every t
            // mirrors them exactly.
            (_bminY, _bmaxY) = (-_bmaxY, -_bminY);
        }
    }

    private void ProjectPolygon()
    {
        var m = _mesh;
        var norm = _normal;

        bool computedNormal = false;
        if (norm.X == 0.0f && norm.Y == 0.0f && norm.Z == 0.0f)
        {
            ComputeNormal(ref norm);
            _normal = norm;
            computedNormal = true;
        }

        int i = Vec3.LongAxis(ref norm);

        _sUnit[i] = 0;
        _sUnit[(i + 1) % 3] = SUnitX;
        _sUnit[(i + 2) % 3] = SUnitY;

        _tUnit[i] = 0;
        _tUnit[(i + 1) % 3] = norm[i] > 0.0f ? -SUnitY : SUnitY;
        _tUnit[(i + 2) % 3] = norm[i] > 0.0f ? SUnitX : -SUnitX;

        // Project the vertices onto the sweep plane, collecting the ST bounds
        // in the same walk (CheckOrientation fixes the t bounds up if it flips).
        bool first = true;
        for (int v = m.V(Mesh.VHead)._next; v != Mesh.VHead; v = m.V(v)._next)
        {
            ref var st = ref m.ST(v);
            Vec3.Dot(ref m.V(v)._coords, ref _sUnit, out st._s);
            Vec3.Dot(ref m.V(v)._coords, ref _tUnit, out st._t);
            if (first)
            {
                _bminX = _bmaxX = st._s;
                _bminY = _bmaxY = st._t;
                first = false;
            }
            else
            {
                if (st._s < _bminX) _bminX = st._s;
                if (st._s > _bmaxX) _bmaxX = st._s;
                if (st._t < _bminY) _bminY = st._t;
                if (st._t > _bmaxY) _bmaxY = st._t;
            }
        }
        if (first)
        {
            // No vertices at all (only degenerate contours were added).
            _bminX = _bmaxX = _bminY = _bmaxY = 0;
        }
        if (computedNormal)
        {
            CheckOrientation();
        }

        // Every projected coordinate must lie strictly inside the sentinel
        // envelope, or the sweep dictionary's ordering breaks down silently.
        // A NaN bound fails these comparisons and is rejected the same way.
        if (!(_bminX > -SentinelCoord && _bmaxX < SentinelCoord
            && _bminY > -SentinelCoord && _bmaxY < SentinelCoord))
        {
            throw new NotSupportedException(
                $"Projected coordinates span [{_bminX}..{_bmaxX}] x [{_bminY}..{_bmaxY}], which reaches the " +
                $"sentinel envelope (+/-{SentinelCoord}). Scale the input down or raise SentinelCoord.");
        }
    }

    /// <summary>
    /// TessellateMonoRegion( face ) tessellates a monotone region
    /// (what else would it do??)  The region must consist of a single
    /// loop of half-edges (see mesh.h) oriented CCW.  "Monotone" in this
    /// case means that any vertical line intersects the interior of the
    /// region in a single interval.
    ///
    /// Tessellation consists of adding interior edges (actually pairs of
    /// half-edges), to split the region into non-overlapping triangles.
    ///
    /// The basic idea is explained in Preparata and Shamos (which I don't
    /// have handy right now), although their implementation is more
    /// complicated than this one.  The are two edge chains, an upper chain
    /// and a lower chain.  We process all vertices from both chains in order,
    /// from right to left.
    ///
    /// The algorithm ensures that the following invariant holds after each
    /// vertex is processed: the untessellated region consists of two
    /// chains, where one chain (say the upper) is a single edge, and
    /// the other chain is concave.  The left vertex of the single edge
    /// is always to the left of all vertices in the concave chain.
    ///
    /// Each step consists of adding the rightmost unprocessed vertex to one
    /// of the two chains, and forming a fan of triangles from the rightmost
    /// of two chain endpoints.  Determining whether we can add each triangle
    /// to the fan is a simple orientation test.  By making the fan as large
    /// as possible, we restore the invariant (check it yourself).
    /// </summary>
    private void TessellateMonoRegion(int face)
    {
        var m = _mesh;

        // All edges are oriented CCW around the boundary of the region.
        // First, find the half-edge whose origin vertex is rightmost.
        // Since the sweep goes from left to right, face->anEdge should
        // be close to the edge we want.
        int up = m.F(face)._anEdge;
        Debug.Assert(m.Lnext(up) != up && m.Lnext(m.Lnext(up)) != up);

        while (VertLeq(m.Dst(up), m.Org(up))) up = m.Lprev(up);
        while (VertLeq(m.Org(up), m.Dst(up))) up = m.Lnext(up);

        int lo = m.Lprev(up);

        while (m.Lnext(up) != lo)
        {
            if (VertLeq(m.Dst(up), m.Org(lo)))
            {
                // up.Dst is on the left. It is safe to form triangles from lo.Org.
                // The EdgeGoesLeft test guarantees progress even when some triangles
                // are CW, given that the upper and lower chains are truly monotone.
                while (m.Lnext(lo) != up && (EdgeGoesLeft(m.Lnext(lo))
                    || EdgeSign(m.Org(lo), m.Dst(lo), m.Dst(m.Lnext(lo))) <= 0.0f))
                {
                    lo = Mesh.Sym(m.Connect(m.Lnext(lo), lo));
                }
                lo = m.Lprev(lo);
            }
            else
            {
                // lo.Org is on the left.  We can make CCW triangles from up.Dst.
                while (m.Lnext(lo) != up && (EdgeGoesRight(m.Lprev(up))
                    || EdgeSign(m.Dst(up), m.Org(up), m.Org(m.Lprev(up))) >= 0.0f))
                {
                    up = Mesh.Sym(m.Connect(up, m.Lprev(up)));
                }
                up = m.Lnext(up);
            }
        }

        // Now lo.Org == up.Dst == the leftmost vertex.  The remaining region
        // can be tessellated in a fan from this leftmost vertex.
        Debug.Assert(m.Lnext(lo) != up);
        while (m.Lnext(m.Lnext(lo)) != up)
        {
            lo = Mesh.Sym(m.Connect(m.Lnext(lo), lo));
        }
    }

    /// <summary>
    /// TessellateInterior( mesh ) tessellates each region of
    /// the mesh which is marked "inside" the polygon. Each such region
    /// must be monotone.
    /// </summary>
    private void TessellateInterior()
    {
        var m = _mesh;
        m.EnsureTessellationFaceCapacity();
        int f, next;
        for (f = m.F(Mesh.FHead)._next; f != Mesh.FHead; f = next)
        {
            // Make sure we don't try to tessellate the new triangles.
            next = m.F(f)._next;
            if (m.F(f)._inside)
            {
                TessellateMonoRegion(f);
            }
        }
    }

    /// <summary>
    /// DiscardExterior zaps (ie. sets to Nil) all faces
    /// which are not marked "inside" the polygon.  Since further mesh operations
    /// on Nil faces are not allowed, the main purpose is to clean up the
    /// mesh so that exterior loops are not represented in the data structure.
    /// </summary>
    private void DiscardExterior()
    {
        var m = _mesh;
        int f, next;

        for (f = m.F(Mesh.FHead)._next; f != Mesh.FHead; f = next)
        {
            // Since f will be destroyed, save its next pointer.
            next = m.F(f)._next;
            if( ! m.F(f)._inside ) {
                m.ZapFace(f);
            }
        }
    }

    /// <summary>
    /// SetWindingNumber( value, keepOnlyBoundary ) resets the
    /// winding numbers on all edges so that regions marked "inside" the
    /// polygon have a winding number of "value", and regions outside
    /// have a winding number of 0.
    ///
    /// If keepOnlyBoundary is TRUE, it also deletes all edges which do not
    /// separate an interior region from an exterior one.
    /// </summary>
    private void SetWindingNumber(int value, bool keepOnlyBoundary)
    {
        var m = _mesh;
        int e, eNext;

        for (e = m.E(Mesh.EHead)._next; e != Mesh.EHead; e = eNext)
        {
            eNext = m.E(e)._next;
            if (m.F(m.Rface(e))._inside != m.F(m.Lface(e))._inside)
            {

                /* This is a boundary edge (one side is interior, one is exterior). */
                m.E(e)._winding = (m.F(m.Lface(e))._inside) ? value : -value;
            }
            else
            {

                /* Both regions are interior, or both are exterior. */
                if (!keepOnlyBoundary)
                {
                    m.E(e)._winding = 0;
                }
                else
                {
                    m.Delete(e);
                }
            }
        }

    }

    private int GetNeighbourFace(int edge)
    {
        var m = _mesh;
        if (m.Rface(edge) == Mesh.Nil)
            return Undef;
        if (!m.F(m.Rface(edge))._inside)
            return Undef;
        return m.F(m.Rface(edge))._n;
    }

    /// <summary>
    /// Sizes the two output arrays for a result of the given shape. With
    /// <see cref="ReuseOutputBuffers"/> set, an array that is already big enough
    /// is kept; every slot below the new counts is overwritten by the caller, and
    /// any vertex slots the previous, larger run filled are cleared so their user
    /// data references do not outlive the result.
    /// </summary>
    private void EnsureOutputBuffers(int elementCapacity, int vertexCount)
    {
        if (!ReuseOutputBuffers)
        {
            // Every slot of _elements up to elementCapacity is written before
            // it can be read (unused polygon slots get Undef), so skip the
            // zero-fill; _vertices holds references and stays zero-initialized.
            _elements = elementCapacity == 0 ? Array.Empty<int>() : GC.AllocateUninitializedArray<int>(elementCapacity);
            _vertices = vertexCount == 0 ? Array.Empty<ContourVertex>() : new ContourVertex[vertexCount];
            _verticesFilled = vertexCount;
            _verticesHadData = false;
            return;
        }

        if (_elements.Length < elementCapacity)
        {
            _elements = GC.AllocateUninitializedArray<int>(Mesh.GrownSize(_elements.Length, elementCapacity, 4));
        }
        if (_vertices.Length < vertexCount)
        {
            _vertices = new ContourVertex[Mesh.GrownSize(_vertices.Length, vertexCount, 4)];
        }
        else if (_verticesHadData && _verticesFilled > vertexCount)
        {
            Array.Clear(_vertices, vertexCount, _verticesFilled - vertexCount);
        }
        _verticesFilled = vertexCount;
        _verticesHadData = false;
    }

    /// <summary>
    /// Presents a deterministic empty result: zero counts, never-null arrays,
    /// and no stale payload reference left in a reused vertex buffer.
    /// </summary>
    private void SetEmptyOutput()
    {
        _vertexCount = 0;
        _elementCount = 0;
        EnsureOutputBuffers(0, 0);
    }

    private void OutputPolymesh(ElementType elementType, int polySize)
    {
        var m = _mesh;
        int v;
        int f;
        int edge;
        int maxFaceCount = 0;
        int maxVertexCount = 0;
        int faceVerts, i;

        if (polySize < 3)
        {
            polySize = 3;
        }
        // Assume that the input data is triangles now.
        // Try to merge as many polygons as possible
        if (polySize > 3)
        {
            m.MergeConvexFaces(polySize);
        }

        // Mark unused
        for (v = m.V(Mesh.VHead)._next; v != Mesh.VHead; v = m.V(v)._next)
            m.V(v)._n = Undef;

        // Create unique IDs for all vertices and faces.
        for (f = m.F(Mesh.FHead)._next; f != Mesh.FHead; f = m.F(f)._next)
        {
            m.F(f)._n = Undef;
            if (!m.F(f)._inside) continue;

            if (NoEmptyPolygons)
            {
                var area = m.FaceArea(f);
                if (Math.Abs(area) < Real.Epsilon)
                {
                    continue;
                }
            }

            int faceStart = m.F(f)._anEdge;
            edge = faceStart;
            faceVerts = 0;
            do {
                v = m.Org(edge);
                if (m.V(v)._n == Undef)
                {
                    m.V(v)._n = maxVertexCount;
                    maxVertexCount++;
                }
                faceVerts++;
                edge = m.Lnext(edge);
            }
            while (edge != faceStart);

            Debug.Assert(faceVerts <= polySize);

            m.F(f)._n = maxFaceCount;
            ++maxFaceCount;
        }

        _elementCount = maxFaceCount;
        if (elementType == ElementType.ConnectedPolygons)
            maxFaceCount *= 2;

        _vertexCount = maxVertexCount;
        EnsureOutputBuffers(maxFaceCount * polySize, _vertexCount);

        // Output vertices.
        for (v = m.V(Mesh.VHead)._next; v != Mesh.VHead; v = m.V(v)._next)
        {
            if (m.V(v)._n != Undef)
            {
                // Store coordinate
                int n = m.V(v)._n;
                var data = m.GetData(v);
                _vertices[n].Position = m.V(v)._coords;
                _vertices[n].Data = data;
                _verticesHadData |= data != null;
            }
        }

        // Output indices.
        int elementIndex = 0;
        for (f = m.F(Mesh.FHead)._next; f != Mesh.FHead; f = m.F(f)._next)
        {
            // The pass above numbered exactly the faces that get emitted and
            // left _n == Undef on every face it skipped, so this one test stands
            // in for both the _inside check and the NoEmptyPolygons area walk.
            if (m.F(f)._n == Undef) continue;

            // Store polygon
            int faceStart = m.F(f)._anEdge;
            edge = faceStart;
            faceVerts = 0;
            do {
                v = m.Org(edge);
                _elements[elementIndex++] = m.V(v)._n;
                faceVerts++;
                edge = m.Lnext(edge);
            } while (edge != faceStart);
            // Fill unused.
            for (i = faceVerts; i < polySize; ++i)
            {
                _elements[elementIndex++] = Undef;
            }

            // Store polygon connectivity
            if (elementType == ElementType.ConnectedPolygons)
            {
                edge = faceStart;
                do
                {
                    _elements[elementIndex++] = GetNeighbourFace(edge);
                    edge = m.Lnext(edge);
                } while (edge != faceStart);
                // Fill unused.
                for (i = faceVerts; i < polySize; ++i)
                {
                    _elements[elementIndex++] = Undef;
                }
            }
        }
    }

    private void OutputContours()
    {
        var m = _mesh;
        int f;
        int edge, start;
        int startVert = 0;
        int vertCount = 0;

        _vertexCount = 0;
        _elementCount = 0;

        for (f = m.F(Mesh.FHead)._next; f != Mesh.FHead; f = m.F(f)._next)
        {
            if (!m.F(f)._inside) continue;

            start = edge = m.F(f)._anEdge;
            do
            {
                ++_vertexCount;
                edge = m.Lnext(edge);
            }
            while (edge != start);

            ++_elementCount;
        }

        EnsureOutputBuffers(_elementCount * 2, _vertexCount);

        int vertIndex = 0;
        int elementIndex = 0;

        startVert = 0;

        for (f = m.F(Mesh.FHead)._next; f != Mesh.FHead; f = m.F(f)._next)
        {
            if (!m.F(f)._inside) continue;

            vertCount = 0;
            start = edge = m.F(f)._anEdge;
            do {
                int org = m.Org(edge);
                var data = m.GetData(org);
                _vertices[vertIndex].Position = m.V(org)._coords;
                _vertices[vertIndex].Data = data;
                _verticesHadData |= data != null;
                ++vertIndex;
                ++vertCount;
                edge = m.Lnext(edge);
            } while (edge != start);

            _elements[elementIndex++] = startVert;
            _elements[elementIndex++] = vertCount;

            startVert += vertCount;
        }
    }

    static void ValidateOrientation(ContourOrientation forceOrientation)
    {
        if (forceOrientation != ContourOrientation.Original
            && forceOrientation != ContourOrientation.Clockwise
            && forceOrientation != ContourOrientation.CounterClockwise)
        {
            throw new ArgumentOutOfRangeException(nameof(forceOrientation), forceOrientation,
                "Unknown ContourOrientation value.");
        }
    }

    static void ValidateContour(ReadOnlySpan<ContourVertex> vertices)
    {
        for (int i = 0; i < vertices.Length; i++)
        {
            ref readonly var p = ref vertices[i].Position;
            if (!Real.IsFinite(p.X) || !Real.IsFinite(p.Y) || !Real.IsFinite(p.Z))
            {
                throw new ArgumentException(
                    $"Contour vertex {i} has a non-finite coordinate ({p.X}, {p.Y}, {p.Z}); NaN and infinity are not tessellatable.",
                    nameof(vertices));
            }
        }
    }

    static void ValidateContour(IList<ContourVertex> vertices)
    {
        for (int i = 0; i < vertices.Count; i++)
        {
            var p = vertices[i].Position;
            if (!Real.IsFinite(p.X) || !Real.IsFinite(p.Y) || !Real.IsFinite(p.Z))
            {
                throw new ArgumentException(
                    $"Contour vertex {i} has a non-finite coordinate ({p.X}, {p.Y}, {p.Z}); NaN and infinity are not tessellatable.",
                    nameof(vertices));
            }
        }
    }

    /// <summary>
    /// Discards any contours added since the last tessellation together with
    /// the current result, leaving the instance empty but keeping its internal
    /// capacity for reuse. Use <see cref="TrimExcess"/> to release the
    /// capacity as well.
    /// </summary>
    public void Reset()
    {
        _mesh.Discard();
        _meshInitialized = false;
        _combineFunc = null;
        _normal = Vec3.Zero;
        SetEmptyOutput();
    }

    /// <summary>
    /// Releases all internal storage — mesh arenas, sweep structures and the
    /// output arrays (even with <see cref="ReuseOutputBuffers"/> set) — and
    /// discards any pending contours and current result. Call after an
    /// atypically large job so the instance stops holding that job's
    /// high-water memory; the next tessellation simply reallocates what it
    /// needs.
    /// </summary>
    public void TrimExcess()
    {
        Reset();
        _mesh.Trim();
        _dict = null!;
        _pq = null!;
        _regions = Array.Empty<ActiveRegionRec>();
        _regionCount = 0;
        _regionFree = Mesh.Nil;
        _scratchRegion = Mesh.Nil;
        _vertices = Array.Empty<ContourVertex>();
        _elements = Array.Empty<int>();
        _verticesFilled = 0;
        _verticesHadData = false;
    }

    /// <summary>
    /// Puts the instance back into a defined, reusable state after an
    /// exception escaped mid-sweep. The mesh links, dictionary, priority queue
    /// and active regions may all be mid-surgery, so the transient structures
    /// are discarded outright rather than trusted, and the result presented is
    /// a deterministic empty one.
    /// </summary>
    private void ResetAfterFailure()
    {
        _mesh.Discard();
        _meshInitialized = false;
        _dict = null!;
        _pq = null!;
        _regionCount = 0;
        _regionFree = Mesh.Nil;
        _scratchRegion = Mesh.Nil;
        _event = Mesh.Nil;
        SetEmptyOutput();
    }

    private static Real SignedArea(IList<ContourVertex> vertices)
    {
        Real area = 0.0f;

        for (int i = 0; i < vertices.Count; i++)
        {
            var v0 = vertices[i];
            var v1 = vertices[(i + 1) % vertices.Count];

            area += v0.Position.X * v1.Position.Y;
            area -= v0.Position.Y * v1.Position.X;
        }

        return 0.5f * area;
    }

    private static Real SignedArea(ReadOnlySpan<ContourVertex> vertices)
    {
        Real area = 0.0f;

        for (int i = 0; i < vertices.Length; i++)
        {
            ref readonly var v0 = ref vertices[i];
            ref readonly var v1 = ref vertices[(i + 1) % vertices.Length];

            area += v0.Position.X * v1.Position.Y;
            area -= v0.Position.Y * v1.Position.X;
        }

        return 0.5f * area;
    }

    /// <summary>
    /// Adds a closed contour to be tessellated.
    /// </summary>
    /// <param name="vertices"> Vertices of the contour. </param>
    /// <param name="forceOrientation">
    /// Orientation of the contour.
    /// <see cref="ContourOrientation.Original"/> keeps the orientation of the input vertices.
    /// <see cref="ContourOrientation.Clockwise"/> and <see cref="ContourOrientation.CounterClockwise"/>
    /// force the vertices to have a specified orientation.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="vertices"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="forceOrientation"/> is not a defined value.</exception>
    /// <exception cref="ArgumentException">A vertex coordinate is NaN or infinite.</exception>
    public void AddContour(ContourVertex[] vertices, ContourOrientation forceOrientation = ContourOrientation.Original)
    {
        if (vertices == null)
        {
            throw new ArgumentNullException(nameof(vertices));
        }
        AddContourInternal(vertices, forceOrientation);
    }

    /// <summary>
    /// Adds a closed contour to be tessellated, without requiring the caller to
    /// materialize an array. See <see cref="AddContour(ContourVertex[], ContourOrientation)"/>.
    /// </summary>
    public void AddContour(ReadOnlySpan<ContourVertex> vertices, ContourOrientation forceOrientation = ContourOrientation.Original)
    {
        ValidateOrientation(forceOrientation);
        ValidateContour(vertices);
        bool reverse = ContourSetup(
            forceOrientation != ContourOrientation.Original ? SignedArea(vertices) : 0.0f, forceOrientation);
        _mesh.EnsureContourCapacity(vertices.Length);

        int e = Mesh.Nil;
        for (int i = 0; i < vertices.Length; ++i)
        {
            int index = reverse ? vertices.Length - 1 - i : i;
            e = AppendContourVertex(e, in vertices[index]);
        }
    }

    /// <summary>
    /// Adds a closed contour to be tessellated.
    /// </summary>
    /// <param name="vertices"> Vertices of the contour. </param>
    /// <param name="forceOrientation">
    /// Orientation of the contour.
    /// <see cref="ContourOrientation.Original"/> keeps the orientation of the input vertices.
    /// <see cref="ContourOrientation.Clockwise"/> and <see cref="ContourOrientation.CounterClockwise"/>
    /// force the vertices to have a specified orientation.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="vertices"/> is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="forceOrientation"/> is not a defined value.</exception>
    /// <exception cref="ArgumentException">A vertex coordinate is NaN or infinite.</exception>
    public void AddContour(IList<ContourVertex> vertices, ContourOrientation forceOrientation = ContourOrientation.Original)
    {
        if (vertices == null)
        {
            throw new ArgumentNullException(nameof(vertices));
        }
        AddContourInternal(vertices, forceOrientation);
    }

    /// <summary>
    /// Appends one vertex to the contour under construction and returns the
    /// current edge. Pass Mesh.Nil for the first vertex of a contour.
    /// </summary>
    private int AppendContourVertex(int e, in ContourVertex vertex)
    {
        var m = _mesh;
        if (e == Mesh.Nil)
        {
            e = m.MakeEdge();
            m.Splice(e, Mesh.Sym(e));
        }
        else
        {
            // Create a new vertex and edge which immediately follow e
            // in the ordering around the left face.
            m.SplitEdge(e);
            e = m.Lnext(e);
        }

        // The new vertex is now e._Org.
        int org = m.Org(e);
        m.V(org)._coords = vertex.Position;
        m.SetData(org, vertex.Data);

        // The winding of an edge says how the winding number changes as we
        // cross from the edge's right face to its left face.  We add the
        // vertices in such an order that a CCW contour will add +1 to
        // the winding number of the region inside the contour.
        m.E(e)._winding = 1;
        m.E(Mesh.Sym(e))._winding = -1;

        return e;
    }

    private bool ContourSetup(Real signedArea, ContourOrientation forceOrientation)
    {
        if (!_meshInitialized)
        {
            _mesh.Init();
            _meshInitialized = true;
        }
        // Standard Cartesian XY convention: positive shoelace area = CCW.
        // Reverse only when the input has the opposite orientation from the
        // one requested. (LibTessDotNet had this comparison inverted; see the
        // ContourOrientation docs.)
        return (forceOrientation == ContourOrientation.Clockwise && signedArea > 0.0f)
            || (forceOrientation == ContourOrientation.CounterClockwise && signedArea < 0.0f);
    }

    // Array fast path: element access goes through 'in' references, no copies.
    private void AddContourInternal(ContourVertex[] vertices, ContourOrientation forceOrientation)
    {
        ValidateOrientation(forceOrientation);
        ValidateContour(vertices);
        bool reverse = ContourSetup(
            forceOrientation != ContourOrientation.Original ? SignedArea(vertices) : 0.0f, forceOrientation);
        _mesh.EnsureContourCapacity(vertices.Length);

        int e = Mesh.Nil;
        for (int i = 0; i < vertices.Length; ++i)
        {
            int index = reverse ? vertices.Length - 1 - i : i;
            e = AppendContourVertex(e, in vertices[index]);
        }
    }

    private void AddContourInternal(IList<ContourVertex> vertices, ContourOrientation forceOrientation)
    {
        if (vertices is ContourVertex[] array)
        {
            AddContourInternal(array, forceOrientation);
            return;
        }

        ValidateOrientation(forceOrientation);
        ValidateContour(vertices);
        bool reverse = ContourSetup(
            forceOrientation != ContourOrientation.Original ? SignedArea(vertices) : 0.0f, forceOrientation);
        _mesh.EnsureContourCapacity(vertices.Count);

        int e = Mesh.Nil;
        for (int i = 0; i < vertices.Count; ++i)
        {
            int index = reverse ? vertices.Count - 1 - i : i;
            var vertex = vertices[index];
            e = AppendContourVertex(e, in vertex);
        }
    }

    /// <summary>
    /// Tessellates the input contours.
    /// </summary>
    /// <param name="windingRule"> Winding rule used for tessellation. See <see cref="WindingRule"/> for details. </param>
    /// <param name="elementType"> Tessellation output type. See <see cref="ElementType"/> for details. </param>
    /// <param name="polySize"> Number of vertices per polygon if output is polygons. </param>
    /// <param name="combineCallback"> Interpolator used to determine the data payload of generated vertices. </param>
    /// <param name="normal"> Normal of the input contours. If set to zero, the normal will be calculated during tessellation. </param>
    /// <exception cref="ArgumentOutOfRangeException">
    /// <paramref name="windingRule"/> or <paramref name="elementType"/> is not a defined value,
    /// or <paramref name="polySize"/> is less than 3 for polygon output.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="normal"/> has a NaN or infinite component.</exception>
    /// <exception cref="InvalidOperationException">
    /// <see cref="SUnitX"/>/<see cref="SUnitY"/> are not finite or are both zero, or
    /// <see cref="SentinelCoord"/> is not a finite positive value.
    /// </exception>
    /// <remarks>
    /// If any exception escapes (including one thrown by the combine callback),
    /// the instance is reset to an empty, reusable state: pending contours are
    /// discarded, the outputs are empty, and no callback reference is retained.
    /// </remarks>
    public void Tessellate(WindingRule windingRule = WindingRule.EvenOdd, ElementType elementType = ElementType.Polygons, int polySize = 3,
        CombineCallback? combineCallback = null, Vec3 normal = new Vec3())
    {
        CombineFunc? adapted = combineCallback == null
            ? null
            : AdaptCombineCallback(combineCallback);
        TessellateCore(windingRule, elementType, polySize, adapted, normal);
    }

    // Keep the capturing lambda in a separate method: otherwise the compiler
    // allocates its closure even when the caller supplies no callback.
    private static CombineFunc AdaptCombineCallback(CombineCallback callback) =>
        (Vec3 position, in VertexCombineSources sources) => callback(
            position,
            new object?[] { sources.Data0, sources.Data1, sources.Data2, sources.Data3 },
            new Real[] { sources.Weight0, sources.Weight1, sources.Weight2, sources.Weight3 });

    /// <summary>
    /// Tessellates the input contours with an allocation-free combine
    /// contract: <paramref name="combine"/> receives each generated
    /// intersection vertex's position and its four weighted sources with no
    /// per-intersection allocation. Otherwise identical to
    /// <see cref="Tessellate(WindingRule, ElementType, int, CombineCallback, Vec3)"/>.
    /// </summary>
    public void Tessellate(CombineFunc? combine, WindingRule windingRule = WindingRule.EvenOdd,
        ElementType elementType = ElementType.Polygons, int polySize = 3, Vec3 normal = new Vec3())
    {
        TessellateCore(windingRule, elementType, polySize, combine, normal);
    }

    private void TessellateCore(WindingRule windingRule, ElementType elementType, int polySize,
        CombineFunc? combine, Vec3 normal)
    {
        // Everything is validated before any state changes, so a rejected call
        // leaves pending contours intact and tessellatable.
        if (windingRule != WindingRule.EvenOdd && windingRule != WindingRule.NonZero
            && windingRule != WindingRule.Positive && windingRule != WindingRule.Negative
            && windingRule != WindingRule.AbsGeqTwo)
        {
            throw new ArgumentOutOfRangeException(nameof(windingRule), windingRule, "Unknown WindingRule value.");
        }
        if (elementType != ElementType.Polygons && elementType != ElementType.ConnectedPolygons
            && elementType != ElementType.BoundaryContours)
        {
            throw new ArgumentOutOfRangeException(nameof(elementType), elementType, "Unknown ElementType value.");
        }
        if (elementType != ElementType.BoundaryContours && polySize < 3)
        {
            throw new ArgumentOutOfRangeException(nameof(polySize), polySize,
                "polySize must be at least 3 for polygon output.");
        }
        if (!Real.IsFinite(normal.X) || !Real.IsFinite(normal.Y) || !Real.IsFinite(normal.Z))
        {
            throw new ArgumentException("The normal must have finite components (pass zero to compute it).", nameof(normal));
        }
        if (!Real.IsFinite(SUnitX) || !Real.IsFinite(SUnitY) || (SUnitX == 0.0f && SUnitY == 0.0f))
        {
            throw new InvalidOperationException("SUnitX and SUnitY must be finite and not both zero.");
        }
        if (!(SentinelCoord > 0.0f) || Real.IsInfinity(SentinelCoord))
        {
            throw new InvalidOperationException("SentinelCoord must be a finite positive value.");
        }

        _normal = normal;
        _windingRule = windingRule;
        _combineFunc = combine;
        SetEmptyOutput();

        bool completed = false;
        try
        {
            if (!_meshInitialized)
            {
                // No input: the empty result set above is the answer.
                completed = true;
                return;
            }

            // Determine the polygon normal and project vertices onto the plane
            // of the polygon.
            ProjectPolygon();

            // ComputeInterior computes the planar arrangement specified
            // by the given contours, and further subdivides this arrangement
            // into regions.  Each region is marked "inside" if it belongs
            // to the polygon, according to the rule given by windingRule.
            // Each interior region is guaranteed be monotone.
            ComputeInterior();

            // If the user wants only the boundary contours, we throw away all edges
            // except those which separate the interior from the exterior.
            // Otherwise we tessellate all the regions marked "inside".
            if (elementType == ElementType.BoundaryContours)
            {
                SetWindingNumber(1, true);
            }
            else
            {
                TessellateInterior();
            }

            _mesh.Check();

            if (elementType == ElementType.BoundaryContours)
            {
                OutputContours();
            }
            else
            {
                OutputPolymesh(elementType, polySize);
            }

            // Release user-data references; the arenas themselves are recycled by
            // the next AddContour.
            _mesh.ClearData();
            _meshInitialized = false;
            completed = true;
        }
        finally
        {
            // The callback must never outlive the call — it can root arbitrary
            // user object graphs — and a failed sweep leaves structures that
            // cannot be trusted for the next run.
            _combineFunc = null;
            if (!completed)
            {
                ResetAfterFailure();
            }
        }
    }
}
