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
using System.Diagnostics;
using System.Runtime.CompilerServices;

#if DOUBLE
namespace LibTessCore.Double;
#else
namespace LibTessCore;
#endif

/// <summary>
/// One vertex of the half-edge mesh. Records live contiguously in the mesh
/// arena and refer to each other by index; <see cref="Mesh.Nil"/> plays the
/// role null used to. User data payloads live in a parallel object array so
/// this record stays free of GC references.
/// </summary>
internal struct VertexRec
{
    internal int _prev, _next;          // global vertex list (circular, head = Mesh.VHead)
    internal int _anEdge;
    internal Vec3 _coords;
    internal int _pqHandle;
    internal int _n;
}

/// <summary>
/// The sweep-plane coordinates of one vertex, held in its own arena parallel to
/// <see cref="VertexRec"/>. Every geometric predicate in <see cref="Geom"/> reads
/// only s and t, so keeping them in an 8-byte record (16 in double precision)
/// puts eight vertices on a cache line instead of the 1.6 that fit when s/t were
/// embedded in the 40-byte vertex record.
/// </summary>
internal struct StRec
{
    internal Real _s, _t;
}

internal struct FaceRec
{
    internal int _prev, _next;          // global face list (circular, head = Mesh.FHead)
    internal int _anEdge;
    internal int _n;
    internal bool _inside;
}

/// <summary>
/// One half-edge. Half-edges are allocated in adjacent pairs, so the symmetric
/// half-edge is simply <c>e ^ 1</c> — the old _Sym field and pair bookkeeping
/// are gone. For an even (canonical) edge, _next links the global edge list
/// forward; for its odd partner, _next holds the backward link, exactly as the
/// original code stored "prev" in Sym->next.
/// </summary>
internal struct EdgeRec
{
    internal int _next;
    internal int _Onext, _Lnext;
    internal int _Org;
    internal int _Lface;
    internal int _activeRegion;
    internal int _winding;
}

/// <summary>
/// The half-edge mesh as index-based struct arenas. Everything the pointer
/// version did with linked class instances happens here on contiguous arrays:
/// allocation is a counter bump or a free-list pop, and resetting the whole
/// mesh between tessellations is O(1) plus clearing the user-data refs.
/// </summary>
internal sealed class Mesh
{
    internal const int Nil = -1;
    internal const int VHead = 0;       // vertex list head sentinel
    internal const int FHead = 0;       // face list head sentinel
    internal const int EHead = 0;       // edge list head sentinel (pair 0/1)
    internal const int EHeadSym = 1;

    // Arenas start empty and grow on first use, so a Tess that never
    // tessellates costs no arrays, and TrimExcess can drop a large job's
    // high-water storage back to nothing.
    internal VertexRec[] _verts = Array.Empty<VertexRec>();
    internal StRec[] _st = Array.Empty<StRec>();
    internal FaceRec[] _faces = Array.Empty<FaceRec>();
    internal EdgeRec[] _edges = Array.Empty<EdgeRec>();

    // Vertex payloads are pay-for-play: most inputs carry no per-vertex data,
    // and for them this array is never allocated, never written and never
    // cleared. It materializes on the first non-null store and from then on
    // grows in lockstep with _verts.
    internal object?[] _vertData = Array.Empty<object?>();
    private bool _hasVertData;

    private int _vertCount, _faceCount, _edgeCount;
    private int _vertFree = Nil, _faceFree = Nil, _edgeFree = Nil;

    // ---- accessors -------------------------------------------------------

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref VertexRec V(int v) => ref _verts[v];
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref StRec ST(int v) => ref _st[v];
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref FaceRec F(int f) => ref _faces[f];
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ref EdgeRec E(int e) => ref _edges[e];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int Sym(int e) => e ^ 1;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Org(int e) => _edges[e]._Org;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Dst(int e) => _edges[e ^ 1]._Org;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetDst(int e, int v) => _edges[e ^ 1]._Org = v;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Lface(int e) => _edges[e]._Lface;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Rface(int e) => _edges[e ^ 1]._Lface;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void SetRface(int e, int f) => _edges[e ^ 1]._Lface = f;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Onext(int e) => _edges[e]._Onext;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Lnext(int e) => _edges[e]._Lnext;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Oprev(int e) => _edges[e ^ 1]._Lnext;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Lprev(int e) => _edges[e]._Onext ^ 1;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Dprev(int e) => _edges[e]._Lnext ^ 1;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Rprev(int e) => _edges[e ^ 1]._Onext;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Dnext(int e) => _edges[e ^ 1]._Onext ^ 1;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Rnext(int e) => _edges[e ^ 1]._Lnext ^ 1;

    /// <summary>Reads a vertex payload; null when no payload was ever stored.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public object? GetData(int v) => _hasVertData ? _vertData[v] : null;

    /// <summary>
    /// Stores a vertex payload. Null stores cost nothing until a non-null
    /// payload has materialized the array.
    /// </summary>
    public void SetData(int v, object? value)
    {
        if (value == null)
        {
            if (_hasVertData)
            {
                _vertData[v] = null;
            }
            return;
        }
        if (_vertData.Length < _verts.Length)
        {
            Array.Resize(ref _vertData, _verts.Length);
        }
        _vertData[v] = value;
        _hasVertData = true;
    }

    public void AddWinding(int eDst, int eSrc)
    {
        _edges[eDst]._winding += _edges[eSrc]._winding;
        _edges[eDst ^ 1]._winding += _edges[eSrc ^ 1]._winding;
    }

    // ---- arena -----------------------------------------------------------

    private int NewVertex()
    {
        int v = _vertFree;
        if (v != Nil)
        {
            _vertFree = _verts[v]._next;
        }
        else
        {
            if (_vertCount == _verts.Length)
            {
                int newSize = checked(Math.Max(64, _verts.Length * 2));
                Array.Resize(ref _verts, newSize);
                Array.Resize(ref _st, newSize);
                if (_hasVertData)
                {
                    Array.Resize(ref _vertData, newSize);
                }
            }
            v = _vertCount++;
        }
        _verts[v] = default;
        _st[v] = default;
        return v;
    }

    private void FreeVertex(int v)
    {
        if (_hasVertData)
        {
            _vertData[v] = null;
        }
        _verts[v]._next = _vertFree;
        _vertFree = v;
    }

    private int NewFace()
    {
        int f = _faceFree;
        if (f != Nil)
        {
            _faceFree = _faces[f]._next;
        }
        else
        {
            if (_faceCount == _faces.Length)
            {
                Array.Resize(ref _faces, checked(Math.Max(64, _faces.Length * 2)));
            }
            f = _faceCount++;
        }
        _faces[f] = default;
        return f;
    }

    private void FreeFace(int f)
    {
        _faces[f]._next = _faceFree;
        _faceFree = f;
    }

    /// <summary>Allocates a half-edge pair; returns the even (canonical) index.</summary>
    private int NewEdgePair()
    {
        int e = _edgeFree;
        if (e != Nil)
        {
            _edgeFree = _edges[e]._next;
        }
        else
        {
            if (_edgeCount + 2 > _edges.Length)
            {
                Array.Resize(ref _edges, checked(Math.Max(128, _edges.Length * 2)));
            }
            e = _edgeCount;
            _edgeCount += 2;
        }
        _edges[e] = default;
        _edges[e + 1] = default;
        return e;
    }

    private void FreeEdgePair(int e)
    {
        e &= ~1;
        _edges[e]._next = _edgeFree;
        _edgeFree = e;
    }

    internal static int GrownSize(int current, int needed, int floor)
    {
        int size = Math.Max(floor, current);
        while (size < needed)
        {
            // Cap the geometric step without overflowing. An impossible request
            // still reaches the array allocator and fails normally.
            if (size > Array.MaxLength / 2)
            {
                return Math.Max(Array.MaxLength, needed);
            }
            size *= 2;
        }
        return size;
    }

    /// <summary>
    /// Reserves room for one incoming contour of the given vertex count — one
    /// vertex record and one half-edge pair per input vertex, plus slack for
    /// the list heads and sweep sentinels. A contour creates only two faces;
    /// triangle faces are reserved separately once the output mode is known.
    /// One resize up front replaces the doubling ladder the append loop would
    /// otherwise climb without changing allocation indices.
    /// </summary>
    public void EnsureContourCapacity(int contourVertexCount)
    {
        if (contourVertexCount <= 0)
        {
            return;
        }
        int vertsNeeded = checked(_vertCount + contourVertexCount + 8);
        if (vertsNeeded > _verts.Length)
        {
            int newSize = GrownSize(_verts.Length, vertsNeeded, 64);
            Array.Resize(ref _verts, newSize);
            Array.Resize(ref _st, newSize);
            if (_hasVertData)
            {
                Array.Resize(ref _vertData, newSize);
            }
        }
        EnsureAdditionalFaceCapacity(2);
        int edgesNeeded = checked(_edgeCount + 2 * contourVertexCount + 8);
        if (edgesNeeded > _edges.Length)
        {
            Array.Resize(ref _edges, GrownSize(_edges.Length, edgesNeeded, 128));
        }
    }

    /// <summary>
    /// Reserves the extra faces needed to triangulate the interior regions.
    /// A retained arena large enough for the vertex high-water count normally
    /// already suffices, so warmed calls skip the counting pass. This shortcut
    /// is only a sizing heuristic: NewFace still grows on demand if necessary.
    /// </summary>
    public void EnsureTessellationFaceCapacity()
    {
        if (_faces.Length >= _vertCount)
        {
            return;
        }

        int additionalFaces = 0;
        for (int f = _faces[FHead]._next; f != FHead; f = _faces[f]._next)
        {
            if (_faces[f]._inside)
            {
                // A monotone n-gon becomes n-2 triangles; its existing face
                // supplies one of those records.
                additionalFaces = checked(additionalFaces + Math.Max(0, FaceVertsCount(f) - 3));
            }
        }
        EnsureAdditionalFaceCapacity(additionalFaces);
    }

    private void EnsureAdditionalFaceCapacity(int additionalFaces)
    {
        int available = _faces.Length - _faceCount;
        // The sweep may have freed many faces. Reuse those slots before
        // deciding that the arena needs to grow, stopping as soon as it fits.
        for (int f = _faceFree; additionalFaces > available && f != Nil; f = _faces[f]._next)
        {
            available++;
        }
        if (additionalFaces > available)
        {
            int needed = checked(_faces.Length + (additionalFaces - available));
            Array.Resize(ref _faces, GrownSize(_faces.Length, needed, 64));
        }
    }

    /// <summary>
    /// Allocates a free-floating vertex slot that is not linked into the
    /// global vertex list (used for candidate intersection points).
    /// </summary>
    public int NewTempVertex() => NewVertex();

    public void FreeTempVertex(int v) => FreeVertex(v);

    /// <summary>
    /// Starts a fresh mesh containing only the three list-head sentinels,
    /// reusing the arrays from previous runs.
    /// </summary>
    public void Init()
    {
        _vertCount = 0;
        _faceCount = 0;
        _edgeCount = 0;
        _vertFree = _faceFree = _edgeFree = Nil;

        int v = NewVertex();
        int f = NewFace();
        int e = NewEdgePair();
        Debug.Assert(v == VHead && f == FHead && e == EHead);

        _verts[v]._prev = _verts[v]._next = v;
        _verts[v]._anEdge = Nil;

        _faces[f]._prev = _faces[f]._next = f;
        _faces[f]._anEdge = Nil;
        _faces[f]._inside = false;

        _edges[e]._next = e;
        _edges[e]._Onext = Nil;
        _edges[e]._Lnext = Nil;
        _edges[e]._Org = Nil;
        _edges[e]._Lface = Nil;
        _edges[e]._winding = 0;
        _edges[e]._activeRegion = Nil;

        int eSym = e + 1;
        _edges[eSym]._next = eSym;
        _edges[eSym]._Onext = Nil;
        _edges[eSym]._Lnext = Nil;
        _edges[eSym]._Org = Nil;
        _edges[eSym]._Lface = Nil;
        _edges[eSym]._winding = 0;
        _edges[eSym]._activeRegion = Nil;
    }

    /// <summary>
    /// Releases the user-data payloads of the finished mesh. The arenas
    /// themselves are recycled by the next <see cref="Init"/>.
    /// </summary>
    public void ClearData()
    {
        if (_hasVertData)
        {
            Array.Clear(_vertData, 0, Math.Min(_vertCount, _vertData.Length));
            _hasVertData = false;
        }
    }

    /// <summary>
    /// Abandons the mesh contents wholesale — used after a failed tessellation,
    /// when the linked structure is mid-surgery and cannot be trusted. Every
    /// payload slot is cleared (the high-water mark is unknown on this path)
    /// and the arenas are kept for reuse; the next Init starts fresh.
    /// </summary>
    public void Discard()
    {
        if (_vertData.Length != 0)
        {
            Array.Clear(_vertData);
        }
        _hasVertData = false;
        _vertCount = 0;
        _faceCount = 0;
        _edgeCount = 0;
        _vertFree = _faceFree = _edgeFree = Nil;
    }

    /// <summary>
    /// Releases all arena storage entirely, returning the mesh to its
    /// just-constructed footprint. Used by <see cref="Tess.TrimExcess"/> after
    /// an atypically large job.
    /// </summary>
    public void Trim()
    {
        Discard();
        _verts = Array.Empty<VertexRec>();
        _st = Array.Empty<StRec>();
        _vertData = Array.Empty<object?>();
        _faces = Array.Empty<FaceRec>();
        _edges = Array.Empty<EdgeRec>();
        _hasVertData = false;
    }

    // ---- primitive topology (was MeshUtils) ------------------------------

    /// <summary>
    /// SpliceRaw( a, b ) is best described by the Guibas/Stolfi paper or the
    /// CS348a notes. Basically it modifies the mesh so that
    /// a->Onext and b->Onext are exchanged. This can have various effects
    /// depending on whether a and b belong to different face or vertex rings.
    /// For more explanation see the intact-mesh Splice() below.
    /// </summary>
    private void SpliceRaw(int a, int b)
    {
        int aOnext = _edges[a]._Onext;
        int bOnext = _edges[b]._Onext;

        _edges[aOnext ^ 1]._Lnext = b;
        _edges[bOnext ^ 1]._Lnext = a;
        _edges[a]._Onext = bOnext;
        _edges[b]._Onext = aOnext;
    }

    /// <summary>
    /// MakeVertex( eOrig, vNext ) attaches a new vertex and makes it the
    /// origin of all edges in the vertex loop to which eOrig belongs. "vNext" gives
    /// a place to insert the new vertex in the global vertex list. We insert
    /// the new vertex *before* vNext so that algorithms which walk the vertex
    /// list will not see the newly created vertices.
    /// </summary>
    private void MakeVertex(int eOrig, int vNext)
    {
        int vNew = NewVertex();

        // insert in circular doubly-linked list before vNext
        int vPrev = _verts[vNext]._prev;
        _verts[vNew]._prev = vPrev;
        _verts[vPrev]._next = vNew;
        _verts[vNew]._next = vNext;
        _verts[vNext]._prev = vNew;

        _verts[vNew]._anEdge = eOrig;
        // leave coords, s, t undefined

        // fix other edges on this vertex loop
        int e = eOrig;
        do {
            _edges[e]._Org = vNew;
            e = _edges[e]._Onext;
        } while (e != eOrig);
    }

    /// <summary>
    /// MakeFace( eOrig, fNext ) attaches a new face and makes it the left
    /// face of all edges in the face loop to which eOrig belongs. "fNext" gives
    /// a place to insert the new face in the global face list. We insert
    /// the new face *before* fNext so that algorithms which walk the face
    /// list will not see the newly created faces.
    /// </summary>
    private void MakeFace(int eOrig, int fNext)
    {
        int fNew = NewFace();

        // insert in circular doubly-linked list before fNext
        int fPrev = _faces[fNext]._prev;
        _faces[fNew]._prev = fPrev;
        _faces[fPrev]._next = fNew;
        _faces[fNew]._next = fNext;
        _faces[fNext]._prev = fNew;

        _faces[fNew]._anEdge = eOrig;

        // The new face is marked "inside" if the old one was. This is a
        // convenience for the common case where a face has been split in two.
        _faces[fNew]._inside = _faces[fNext]._inside;

        // fix other edges on this face loop
        int e = eOrig;
        do {
            _edges[e]._Lface = fNew;
            e = _edges[e]._Lnext;
        } while (e != eOrig);
    }

    /// <summary>
    /// MakeEdgeRaw creates a new pair of half-edges which form their own loop.
    /// No vertex or face structures are allocated, but these must be assigned
    /// before the current edge operation is completed.
    /// </summary>
    private int MakeEdgeRaw(int eNext)
    {
        Debug.Assert(eNext != Nil);

        int e = NewEdgePair();
        int eSym = e + 1;

        // Make sure eNext points to the first edge of the edge pair
        eNext &= ~1;

        // Insert in circular doubly-linked list before eNext.
        // Note that the prev pointer is stored in Sym->next.
        int ePrev = _edges[eNext ^ 1]._next;
        _edges[eSym]._next = ePrev;
        _edges[ePrev ^ 1]._next = e;
        _edges[e]._next = eNext;
        _edges[eNext ^ 1]._next = eSym;

        _edges[e]._Onext = e;
        _edges[e]._Lnext = eSym;
        _edges[e]._Org = Nil;
        _edges[e]._Lface = Nil;
        _edges[e]._winding = 0;
        _edges[e]._activeRegion = Nil;

        _edges[eSym]._Onext = eSym;
        _edges[eSym]._Lnext = e;
        _edges[eSym]._Org = Nil;
        _edges[eSym]._Lface = Nil;
        _edges[eSym]._winding = 0;
        _edges[eSym]._activeRegion = Nil;

        return e;
    }

    /// <summary>
    /// KillEdge( eDel ) destroys an edge (the half-edges eDel and its Sym),
    /// and removes from the global edge list.
    /// </summary>
    private void KillEdge(int eDel)
    {
        // Half-edges are allocated in pairs — normalize to the canonical one
        eDel &= ~1;

        // delete from circular doubly-linked list
        int eNext = _edges[eDel]._next;
        int ePrev = _edges[eDel ^ 1]._next;
        _edges[eNext ^ 1]._next = ePrev;
        _edges[ePrev ^ 1]._next = eNext;

        FreeEdgePair(eDel);
    }

    /// <summary>
    /// KillVertex( vDel ) destroys a vertex and removes it from the global
    /// vertex list. It updates the vertex loop to point to a given new vertex.
    /// </summary>
    private void KillVertex(int vDel, int newOrg)
    {
        int eStart = _verts[vDel]._anEdge;

        // change the origin of all affected edges
        int e = eStart;
        do {
            _edges[e]._Org = newOrg;
            e = _edges[e]._Onext;
        } while (e != eStart);

        // delete from circular doubly-linked list
        int vPrev = _verts[vDel]._prev;
        int vNext = _verts[vDel]._next;
        _verts[vNext]._prev = vPrev;
        _verts[vPrev]._next = vNext;

        FreeVertex(vDel);
    }

    /// <summary>
    /// KillFace( fDel ) destroys a face and removes it from the global face
    /// list. It updates the face loop to point to a given new face.
    /// </summary>
    private void KillFace(int fDel, int newLFace)
    {
        int eStart = _faces[fDel]._anEdge;

        // change the left face of all affected edges
        int e = eStart;
        do {
            _edges[e]._Lface = newLFace;
            e = _edges[e]._Lnext;
        } while (e != eStart);

        // delete from circular doubly-linked list
        int fPrev = _faces[fDel]._prev;
        int fNext = _faces[fDel]._next;
        _faces[fNext]._prev = fPrev;
        _faces[fPrev]._next = fNext;

        FreeFace(fDel);
    }

    /// <summary>
    /// Return signed area of face.
    /// </summary>
    public Real FaceArea(int f)
    {
        Real area = 0;
        int e = _faces[f]._anEdge;
        do
        {
            area += (_st[_edges[e]._Org]._s - _st[Dst(e)]._s) * (_st[_edges[e]._Org]._t + _st[Dst(e)]._t);
            e = _edges[e]._Lnext;
        } while (e != _faces[f]._anEdge);
        return area;
    }

    public int FaceVertsCount(int f)
    {
        int n = 0;
        int eCur = _faces[f]._anEdge;
        do {
            n++;
            eCur = _edges[eCur]._Lnext;
        } while (eCur != _faces[f]._anEdge);
        return n;
    }

    // ---- intact-mesh operations (was the Mesh class) ---------------------

    /// <summary>
    /// Creates one edge, two vertices and a loop (face).
    /// The loop consists of the two new half-edges.
    /// </summary>
    public int MakeEdge()
    {
        int e = MakeEdgeRaw(EHead);

        MakeVertex(e, VHead);
        MakeVertex(e ^ 1, VHead);
        MakeFace(e, FHead);

        return e;
    }

    /// <summary>
    /// Splice is the basic operation for changing the
    /// mesh connectivity and topology.  It changes the mesh so that
    ///     eOrg->Onext = OLD( eDst->Onext )
    ///     eDst->Onext = OLD( eOrg->Onext )
    /// where OLD(...) means the value before the meshSplice operation.
    ///
    /// This can have two effects on the vertex structure:
    ///  - if eOrg->Org != eDst->Org, the two vertices are merged together
    ///  - if eOrg->Org == eDst->Org, the origin is split into two vertices
    /// In both cases, eDst->Org is changed and eOrg->Org is untouched.
    ///
    /// Similarly (and independently) for the face structure,
    ///  - if eOrg->Lface == eDst->Lface, one loop is split into two
    ///  - if eOrg->Lface != eDst->Lface, two distinct loops are joined into one
    /// In both cases, eDst->Lface is changed and eOrg->Lface is unaffected.
    ///
    /// Some special cases:
    /// If eDst == eOrg, the operation has no effect.
    /// If eDst == eOrg->Lnext, the new face will have a single edge.
    /// If eDst == eOrg->Lprev, the old face will have a single edge.
    /// If eDst == eOrg->Onext, the new vertex will have a single edge.
    /// If eDst == eOrg->Oprev, the old vertex will have a single edge.
    /// </summary>
    public void Splice(int eOrg, int eDst)
    {
        if (eOrg == eDst)
        {
            return;
        }

        bool joiningVertices = false;
        if (_edges[eDst]._Org != _edges[eOrg]._Org)
        {
            // We are merging two disjoint vertices -- destroy eDst->Org
            joiningVertices = true;
            KillVertex(_edges[eDst]._Org, _edges[eOrg]._Org);
        }
        bool joiningLoops = false;
        if (_edges[eDst]._Lface != _edges[eOrg]._Lface)
        {
            // We are connecting two disjoint loops -- destroy eDst->Lface
            joiningLoops = true;
            KillFace(_edges[eDst]._Lface, _edges[eOrg]._Lface);
        }

        // Change the edge structure
        SpliceRaw(eDst, eOrg);

        if (!joiningVertices)
        {
            // We split one vertex into two -- the new vertex is eDst->Org.
            // Make sure the old vertex points to a valid half-edge.
            MakeVertex(eDst, _edges[eOrg]._Org);
            _verts[_edges[eOrg]._Org]._anEdge = eOrg;
        }
        if (!joiningLoops)
        {
            // We split one loop into two -- the new loop is eDst->Lface.
            // Make sure the old face points to a valid half-edge.
            MakeFace(eDst, _edges[eOrg]._Lface);
            _faces[_edges[eOrg]._Lface]._anEdge = eOrg;
        }
    }

    /// <summary>
    /// Removes the edge eDel. There are several cases:
    /// if (eDel->Lface != eDel->Rface), we join two loops into one; the loop
    /// eDel->Lface is deleted. Otherwise, we are splitting one loop into two;
    /// the newly created loop will contain eDel->Dst. If the deletion of eDel
    /// would create isolated vertices, those are deleted as well.
    /// </summary>
    public void Delete(int eDel)
    {
        int eDelSym = eDel ^ 1;

        // First step: disconnect the origin vertex eDel->Org.  We make all
        // changes to get a consistent mesh in this "intermediate" state.

        bool joiningLoops = false;
        if (_edges[eDel]._Lface != Rface(eDel))
        {
            // We are joining two loops into one -- remove the left face
            joiningLoops = true;
            KillFace(_edges[eDel]._Lface, Rface(eDel));
        }

        if (_edges[eDel]._Onext == eDel)
        {
            KillVertex(_edges[eDel]._Org, Nil);
        }
        else
        {
            // Make sure that eDel->Org and eDel->Rface point to valid half-edges
            _faces[Rface(eDel)]._anEdge = Oprev(eDel);
            _verts[_edges[eDel]._Org]._anEdge = _edges[eDel]._Onext;

            SpliceRaw(eDel, Oprev(eDel));

            if (!joiningLoops)
            {
                // We are splitting one loop into two -- create a new loop for eDel.
                MakeFace(eDel, _edges[eDel]._Lface);
            }
        }

        // Claim: the mesh is now in a consistent state, except that eDel->Org
        // may have been deleted.  Now we disconnect eDel->Dst.

        if (_edges[eDelSym]._Onext == eDelSym)
        {
            KillVertex(_edges[eDelSym]._Org, Nil);
            KillFace(_edges[eDelSym]._Lface, Nil);
        }
        else
        {
            // Make sure that eDel->Dst and eDel->Lface point to valid half-edges
            _faces[_edges[eDel]._Lface]._anEdge = Oprev(eDelSym);
            _verts[_edges[eDelSym]._Org]._anEdge = _edges[eDelSym]._Onext;
            SpliceRaw(eDelSym, Oprev(eDelSym));
        }

        // Any isolated vertices or faces have already been freed.
        KillEdge(eDel);
    }

    /// <summary>
    /// Creates a new edge such that eNew == eOrg.Lnext and eNew.Dst is a newly created vertex.
    /// eOrg and eNew will have the same left face.
    /// </summary>
    public int AddEdgeVertex(int eOrg)
    {
        int eNew = MakeEdgeRaw(eOrg);
        int eNewSym = eNew ^ 1;

        // Connect the new edge appropriately
        SpliceRaw(eNew, _edges[eOrg]._Lnext);

        // Set vertex and face information
        _edges[eNew]._Org = Dst(eOrg);
        MakeVertex(eNewSym, _edges[eNew]._Org);
        _edges[eNew]._Lface = _edges[eNewSym]._Lface = _edges[eOrg]._Lface;

        return eNew;
    }

    /// <summary>
    /// Splits eOrg into two edges eOrg and eNew such that eNew == eOrg.Lnext.
    /// The new vertex is eOrg.Dst == eNew.Org.
    /// eOrg and eNew will have the same left face.
    /// </summary>
    public int SplitEdge(int eOrg)
    {
        int eTmp = AddEdgeVertex(eOrg);
        int eNew = eTmp ^ 1;

        // Disconnect eOrg from eOrg->Dst and connect it to eNew->Org
        SpliceRaw(eOrg ^ 1, Oprev(eOrg ^ 1));
        SpliceRaw(eOrg ^ 1, eNew);

        // Set the vertex and face information
        SetDst(eOrg, _edges[eNew]._Org);
        _verts[Dst(eNew)]._anEdge = eNew ^ 1; // may have pointed to eOrg->Sym
        SetRface(eNew, Rface(eOrg));
        _edges[eNew]._winding = _edges[eOrg]._winding; // copy old winding information
        _edges[eNew ^ 1]._winding = _edges[eOrg ^ 1]._winding;

        return eNew;
    }

    /// <summary>
    /// Creates a new edge from eOrg->Dst to eDst->Org, and returns the corresponding half-edge eNew.
    /// If eOrg->Lface == eDst->Lface, this splits one loop into two,
    /// and the newly created loop is eNew->Lface.  Otherwise, two disjoint
    /// loops are merged into one, and the loop eDst->Lface is destroyed.
    ///
    /// If (eOrg == eDst), the new face will have only two edges.
    /// If (eOrg->Lnext == eDst), the old face is reduced to a single edge.
    /// If (eOrg->Lnext->Lnext == eDst), the old face is reduced to two edges.
    /// </summary>
    public int Connect(int eOrg, int eDst)
    {
        int eNew = MakeEdgeRaw(eOrg);
        int eNewSym = eNew ^ 1;

        bool joiningLoops = false;
        if (_edges[eDst]._Lface != _edges[eOrg]._Lface)
        {
            // We are connecting two disjoint loops -- destroy eDst->Lface
            joiningLoops = true;
            KillFace(_edges[eDst]._Lface, _edges[eOrg]._Lface);
        }

        // Connect the new edge appropriately
        SpliceRaw(eNew, _edges[eOrg]._Lnext);
        SpliceRaw(eNewSym, eDst);

        // Set the vertex and face information
        _edges[eNew]._Org = Dst(eOrg);
        _edges[eNewSym]._Org = _edges[eDst]._Org;
        _edges[eNew]._Lface = _edges[eNewSym]._Lface = _edges[eOrg]._Lface;

        // Make sure the old face points to a valid half-edge
        _faces[_edges[eOrg]._Lface]._anEdge = eNewSym;

        if (!joiningLoops)
        {
            MakeFace(eNew, _edges[eOrg]._Lface);
        }

        return eNew;
    }

    /// <summary>
    /// Destroys a face and removes it from the global face list. All edges of
    /// fZap will have a Nil left face. Any edges which
    /// also have a Nil right face are deleted entirely
    /// (along with any isolated vertices this produces).
    /// An entire mesh can be deleted by zapping its faces, one at a time,
    /// in any order. Zapped faces cannot be used in further mesh operations!
    /// </summary>
    public void ZapFace(int fZap)
    {
        int eStart = _faces[fZap]._anEdge;

        // walk around face, deleting edges whose right face is also Nil
        int eNext = _edges[eStart]._Lnext;
        int e, eSym;
        do {
            e = eNext;
            eNext = _edges[e]._Lnext;

            _edges[e]._Lface = Nil;
            if (Rface(e) == Nil)
            {
                // delete the edge -- see Delete above

                if (_edges[e]._Onext == e)
                {
                    KillVertex(_edges[e]._Org, Nil);
                }
                else
                {
                    // Make sure that e._Org points to a valid half-edge
                    _verts[_edges[e]._Org]._anEdge = _edges[e]._Onext;
                    SpliceRaw(e, Oprev(e));
                }
                eSym = e ^ 1;
                if (_edges[eSym]._Onext == eSym)
                {
                    KillVertex(_edges[eSym]._Org, Nil);
                }
                else
                {
                    // Make sure that eSym._Org points to a valid half-edge
                    _verts[_edges[eSym]._Org]._anEdge = _edges[eSym]._Onext;
                    SpliceRaw(eSym, Oprev(eSym));
                }
                KillEdge(e);
            }
        } while (e != eStart);

        /* delete from circular doubly-linked list */
        int fPrev = _faces[fZap]._prev;
        int fNext = _faces[fZap]._next;
        _faces[fNext]._prev = fPrev;
        _faces[fPrev]._next = fNext;

        FreeFace(fZap);
    }

    public void MergeConvexFaces(int maxVertsPerFace)
    {
        // Count every face's vertices once up front, carried in the _n slot
        // (free until OutputPolymesh assigns ids later). The original called
        // FaceVertsCount for both faces at every candidate edge, walking each
        // face loop again and again — quadratic in the merged face size.
        for (int f = _faces[FHead]._next; f != FHead; f = _faces[f]._next)
        {
            _faces[f]._n = FaceVertsCount(f);
        }

        for (int f = _faces[FHead]._next; f != FHead; f = _faces[f]._next)
        {
            // Skip faces which are outside the result
            if (!_faces[f]._inside)
            {
                continue;
            }

            int eCur = _faces[f]._anEdge;
            int vStart = _edges[eCur]._Org;

            while (true)
            {
                int eNext = _edges[eCur]._Lnext;
                int eSym = eCur ^ 1;

                if (Lface(eSym) != Nil && _faces[Lface(eSym)]._inside)
                {
                    // Try to merge the neighbour faces if the resulting polygons
                    // does not exceed maximum number of vertices.
                    int curNv = _faces[f]._n;
                    int symNv = _faces[Lface(eSym)]._n;
                    if ((curNv + symNv - 2) <= maxVertsPerFace)
                    {
                        // Merge if the resulting poly is convex.
                        if (Geom.VertCCW(in _st[Org(Lprev(eCur))], in _st[Org(eCur)], in _st[Org(Lnext(Lnext(eSym)))]) &&
                            Geom.VertCCW(in _st[Org(Lprev(eSym))], in _st[Org(eSym)], in _st[Org(Lnext(Lnext(eCur)))]))
                        {
                            eNext = _edges[eSym]._Lnext;
                            Delete(eSym);
                            // f absorbed the neighbour (Delete removes the
                            // shared edge pair, keeping eCur's right face).
                            _faces[f]._n = curNv + symNv - 2;
                            eCur = Nil;
                        }
                    }
                }

                if (eCur != Nil && Org(Lnext(eCur)) == vStart)
                    break;

                // Continue to next edge.
                eCur = eNext;
            }
        }
    }

    [Conditional("DEBUG")]
    public void Check()
    {
        int e;

        int fPrev = FHead, f;
        for (fPrev = FHead; (f = _faces[fPrev]._next) != FHead; fPrev = f)
        {
            e = _faces[f]._anEdge;
            do {
                Debug.Assert((Onext(Lnext(e)) ^ 1) == e);
                Debug.Assert(Lnext(Onext(e) ^ 1) == e);
                Debug.Assert(_edges[e]._Lface == f);
                e = _edges[e]._Lnext;
            } while (e != _faces[f]._anEdge);
        }
        Debug.Assert(_faces[f]._prev == fPrev && _faces[f]._anEdge == Nil);

        int vPrev = VHead, v;
        for (vPrev = VHead; (v = _verts[vPrev]._next) != VHead; vPrev = v)
        {
            Debug.Assert(_verts[v]._prev == vPrev);
            e = _verts[v]._anEdge;
            do
            {
                Debug.Assert((Onext(Lnext(e)) ^ 1) == e);
                Debug.Assert(Lnext(Onext(e) ^ 1) == e);
                Debug.Assert(_edges[e]._Org == v);
                e = _edges[e]._Onext;
            } while (e != _verts[v]._anEdge);
        }
        Debug.Assert(_verts[v]._prev == vPrev && _verts[v]._anEdge == Nil);

        int ePrev = EHead;
        for (ePrev = EHead; (e = _edges[ePrev]._next) != EHead; ePrev = e)
        {
            Debug.Assert(_edges[e ^ 1]._next == (ePrev ^ 1));
            Debug.Assert(_edges[e]._Org != Nil);
            Debug.Assert(Dst(e) != Nil);
            Debug.Assert((Onext(Lnext(e)) ^ 1) == e);
            Debug.Assert(Lnext(Onext(e) ^ 1) == e);
        }
        Debug.Assert(_edges[e ^ 1]._next == (ePrev ^ 1)
            && (e ^ 1) == EHeadSym
            && _edges[e]._Org == Nil && Dst(e) == Nil
            && _edges[e]._Lface == Nil && Rface(e) == Nil);
    }
}
