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
/// A region of the sweep line between two adjacent edges. Records live in an
/// arena on the Tess instance; the free list threads through _eUp.
/// </summary>
internal struct ActiveRegionRec
{
    internal int _eUp;                  // mesh edge
    internal int _nodeUp;               // dict node
    internal int _windingNumber;
    internal bool _inside, _sentinel, _dirty, _fixUpperEdge;
}

public partial class Tess
{
    private ActiveRegionRec[] _regions = Array.Empty<ActiveRegionRec>();
    private int _regionCount;
    private int _regionFree = Mesh.Nil;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref ActiveRegionRec R(int reg) => ref _regions[reg];

    private int NewRegion()
    {
        int reg = _regionFree;
        if (reg != Mesh.Nil)
        {
            _regionFree = _regions[reg]._eUp;
        }
        else
        {
            if (_regionCount == _regions.Length)
            {
                Array.Resize(ref _regions, checked(Math.Max(64, _regions.Length * 2)));
            }
            reg = _regionCount++;
        }
        _regions[reg] = default;
        _regions[reg]._eUp = Mesh.Nil;
        _regions[reg]._nodeUp = Mesh.Nil;
        return reg;
    }

    private void FreeRegion(int reg)
    {
        _regions[reg]._eUp = _regionFree;
        _regionFree = reg;
    }

    // Predicate shorthands over vertex indices, so the sweep code below reads
    // like the pointer-based original.
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool VertLeq(int a, int b) => Geom.VertLeq(in _mesh.ST(a), in _mesh.ST(b));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool VertEq(int a, int b) => Geom.VertEq(in _mesh.ST(a), in _mesh.ST(b));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Real EdgeSign(int u, int v, int w) => Geom.EdgeSign(in _mesh.ST(u), in _mesh.ST(v), in _mesh.ST(w));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private Real EdgeEval(int u, int v, int w) => Geom.EdgeEval(in _mesh.ST(u), in _mesh.ST(v), in _mesh.ST(w));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool EdgeGoesLeft(int e) => VertLeq(_mesh.Dst(e), _mesh.Org(e));
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private bool EdgeGoesRight(int e) => VertLeq(_mesh.Org(e), _mesh.Dst(e));

    private int RegionBelow(int reg)
    {
        return _dict.Key(_dict.Prev(R(reg)._nodeUp));
    }

    private int RegionAbove(int reg)
    {
        return _dict.Key(_dict.Next(R(reg)._nodeUp));
    }

    /// <summary>
    /// Both edges must be directed from right to left (this is the canonical
    /// direction for the upper edge of each region).
    ///
    /// The strategy is to evaluate a "t" value for each edge at the
    /// current sweep line position, given by tess->event. The calculations
    /// are designed to be very stable, but of course they are not perfect.
    ///
    /// Special case: if both edge destinations are at the sweep event,
    /// we sort the edges by slope (they would otherwise compare equally).
    /// </summary>
    internal bool EdgeLeq(int reg1, int reg2)
    {
        var m = _mesh;
        int e1 = R(reg1)._eUp;
        int e2 = R(reg2)._eUp;

        if (m.Dst(e1) == _event)
        {
            if (m.Dst(e2) == _event)
            {
                // Two edges right of the sweep line which meet at the sweep event.
                // Sort them by slope.
                if (VertLeq(m.Org(e1), m.Org(e2)))
                {
                    return EdgeSign(m.Dst(e2), m.Org(e1), m.Org(e2)) <= 0.0f;
                }
                return EdgeSign(m.Dst(e1), m.Org(e2), m.Org(e1)) >= 0.0f;
            }
            return EdgeSign(m.Dst(e2), _event, m.Org(e2)) <= 0.0f;
        }
        if (m.Dst(e2) == _event)
        {
            return EdgeSign(m.Dst(e1), _event, m.Org(e1)) >= 0.0f;
        }

        // General case - compute signed distance *from* e1, e2 to event
        var t1 = EdgeEval(m.Dst(e1), _event, m.Org(e1));
        var t2 = EdgeEval(m.Dst(e2), _event, m.Org(e2));
        return (t1 >= t2);
    }

    // Precomputed left-hand side of EdgeLeq, for the one caller that compares a
    // single fixed region against every node it walks past.
    private int _fixedDst1, _fixedOrg1;
    private bool _fixedDst1IsEvent, _fixedSign1;
    private Real _fixedT1;

    /// <summary>
    /// <see cref="Dict.Find"/> scans the active-region list comparing one fixed
    /// key against each node in turn, so everything EdgeLeq derives from that
    /// key — including the whole EdgeEval of its upper edge — is loop-invariant.
    /// The scan averages well over a hundred nodes on real input, so recomputing
    /// it per node dominated the sweep. This hoists that half out of the loop;
    /// <see cref="EdgeLeqFixed"/> then performs the identical arithmetic on the
    /// varying half, so the ordering it produces is unchanged.
    /// </summary>
    internal void PrepareEdgeLeqFixed(int reg1)
    {
        var m = _mesh;
        int e1 = R(reg1)._eUp;
        _fixedDst1 = m.Dst(e1);
        _fixedOrg1 = m.Org(e1);
        _fixedDst1IsEvent = _fixedDst1 == _event;
        if (!_fixedDst1IsEvent)
        {
            _fixedSign1 = EdgeSign(_fixedDst1, _event, _fixedOrg1) >= 0.0f;
            _fixedT1 = EdgeEval(_fixedDst1, _event, _fixedOrg1);
        }
    }

    /// <summary>
    /// EdgeLeq(fixed, reg2) using the values cached by
    /// <see cref="PrepareEdgeLeqFixed"/>. Every branch mirrors
    /// <see cref="EdgeLeq"/> operation for operation.
    /// </summary>
    internal bool EdgeLeqFixed(int reg2)
    {
        var m = _mesh;
        int e2 = R(reg2)._eUp;
        int dst2 = m.Dst(e2);

        if (_fixedDst1IsEvent)
        {
            int org2 = m.Org(e2);
            if (dst2 == _event)
            {
                // Two edges right of the sweep line which meet at the sweep event.
                // Sort them by slope.
                if (VertLeq(_fixedOrg1, org2))
                {
                    return EdgeSign(dst2, _fixedOrg1, org2) <= 0.0f;
                }
                return EdgeSign(_fixedDst1, org2, _fixedOrg1) >= 0.0f;
            }
            return EdgeSign(dst2, _event, org2) <= 0.0f;
        }
        if (dst2 == _event)
        {
            return _fixedSign1;
        }

        // General case - compute signed distance *from* e1, e2 to event
        return _fixedT1 >= EdgeEval(dst2, _event, m.Org(e2));
    }

    private void DeleteRegion(int reg)
    {
        if (R(reg)._fixUpperEdge)
        {
            // It was created with zero winding number, so it better be
            // deleted with zero winding number (ie. it better not get merged
            // with a real edge).
            Debug.Assert(_mesh.E(R(reg)._eUp)._winding == 0);
        }
        _mesh.E(R(reg)._eUp)._activeRegion = Mesh.Nil;
        _dict.Remove(R(reg)._nodeUp);
        FreeRegion(reg);
    }

    /// <summary>
    /// Replace an upper edge which needs fixing (see ConnectRightVertex).
    /// </summary>
    private void FixUpperEdge(int reg, int newEdge)
    {
        Debug.Assert(R(reg)._fixUpperEdge);
        _mesh.Delete(R(reg)._eUp);
        R(reg)._fixUpperEdge = false;
        R(reg)._eUp = newEdge;
        _mesh.E(newEdge)._activeRegion = reg;
    }

    private int TopLeftRegion(int reg)
    {
        var m = _mesh;
        int org = m.Org(R(reg)._eUp);

        // Find the region above the uppermost edge with the same origin
        do {
            reg = RegionAbove(reg);
        } while (m.Org(R(reg)._eUp) == org);

        // If the edge above was a temporary edge introduced by ConnectRightVertex,
        // now is the time to fix it.
        if (R(reg)._fixUpperEdge)
        {
            int e = m.Connect(Mesh.Sym(R(RegionBelow(reg))._eUp), m.Lnext(R(reg)._eUp));
            FixUpperEdge(reg, e);
            reg = RegionAbove(reg);
        }

        return reg;
    }

    private int TopRightRegion(int reg)
    {
        var m = _mesh;
        int dst = m.Dst(R(reg)._eUp);

        // Find the region above the uppermost edge with the same destination
        do {
            reg = RegionAbove(reg);
        } while (m.Dst(R(reg)._eUp) == dst);

        return reg;
    }

    /// <summary>
    /// Add a new active region to the sweep line, *somewhere* below "regAbove"
    /// (according to where the new edge belongs in the sweep-line dictionary).
    /// The upper edge of the new region will be "eNewUp".
    /// Winding number and "inside" flag are not updated.
    /// </summary>
    private int AddRegionBelow(int regAbove, int eNewUp)
    {
        int regNew = NewRegion();

        R(regNew)._eUp = eNewUp;
        int node = _dict.InsertBefore(R(regAbove)._nodeUp, regNew);
        R(regNew)._nodeUp = node;
        R(regNew)._fixUpperEdge = false;
        R(regNew)._sentinel = false;
        R(regNew)._dirty = false;

        _mesh.E(eNewUp)._activeRegion = regNew;

        return regNew;
    }

    private void ComputeWinding(int reg)
    {
        R(reg)._windingNumber = R(RegionAbove(reg))._windingNumber + _mesh.E(R(reg)._eUp)._winding;
        R(reg)._inside = Geom.IsWindingInside(_windingRule, R(reg)._windingNumber);
    }

    /// <summary>
    /// Delete a region from the sweep line. This happens when the upper
    /// and lower chains of a region meet (at a vertex on the sweep line).
    /// The "inside" flag is copied to the appropriate mesh face (we could
    /// not do this before -- since the structure of the mesh is always
    /// changing, this face may not have even existed until now).
    /// </summary>
    private void FinishRegion(int reg)
    {
        int e = R(reg)._eUp;
        int f = _mesh.Lface(e);

        _mesh.F(f)._inside = R(reg)._inside;
        _mesh.F(f)._anEdge = e;
        DeleteRegion(reg);
    }

    /// <summary>
    /// We are given a vertex with one or more left-going edges.  All affected
    /// edges should be in the edge dictionary.  Starting at regFirst->eUp,
    /// we walk down deleting all regions where both edges have the same
    /// origin vOrg.  At the same time we copy the "inside" flag from the
    /// active region to the face, since at this point each face will belong
    /// to at most one region (this was not necessarily true until this point
    /// in the sweep).  The walk stops at the region above regLast; if regLast
    /// is Nil we walk as far as possible.  At the same time we relink the
    /// mesh if necessary, so that the ordering of edges around vOrg is the
    /// same as in the dictionary.
    /// </summary>
    private int FinishLeftRegions(int regFirst, int regLast)
    {
        var m = _mesh;
        int regPrev = regFirst;
        int ePrev = R(regFirst)._eUp;

        while (regPrev != regLast)
        {
            R(regPrev)._fixUpperEdge = false;	// placement was OK
            int reg = RegionBelow(regPrev);
            int e = R(reg)._eUp;
            if (m.Org(e) != m.Org(ePrev))
            {
                if (!R(reg)._fixUpperEdge)
                {
                    // Remove the last left-going edge.  Even though there are no further
                    // edges in the dictionary with this origin, there may be further
                    // such edges in the mesh (if we are adding left edges to a vertex
                    // that has already been processed).  Thus it is important to call
                    // FinishRegion rather than just DeleteRegion.
                    FinishRegion(regPrev);
                    break;
                }
                // If the edge below was a temporary edge introduced by
                // ConnectRightVertex, now is the time to fix it.
                e = m.Connect(m.Lprev(ePrev), Mesh.Sym(e));
                FixUpperEdge(reg, e);
            }

            // Relink edges so that ePrev.Onext == e
            if (m.Onext(ePrev) != e)
            {
                m.Splice(m.Oprev(e), e);
                m.Splice(ePrev, e);
            }
            FinishRegion(regPrev); // may change reg.eUp
            ePrev = R(reg)._eUp;
            regPrev = reg;
        }

        return ePrev;
    }

    /// <summary>
    /// Purpose: insert right-going edges into the edge dictionary, and update
    /// winding numbers and mesh connectivity appropriately.  All right-going
    /// edges share a common origin vOrg.  Edges are inserted CCW starting at
    /// eFirst; the last edge inserted is eLast.Oprev.  If vOrg has any
    /// left-going edges already processed, then eTopLeft must be the edge
    /// such that an imaginary upward vertical segment from vOrg would be
    /// contained between eTopLeft.Oprev and eTopLeft; otherwise eTopLeft
    /// should be Nil.
    /// </summary>
    private void AddRightEdges(int regUp, int eFirst, int eLast, int eTopLeft, bool cleanUp)
    {
        var m = _mesh;
        bool firstTime = true;

        int e = eFirst; do
        {
            Debug.Assert(VertLeq(m.Org(e), m.Dst(e)));
            AddRegionBelow(regUp, Mesh.Sym(e));
            e = m.Onext(e);
        } while (e != eLast);

        // Walk *all* right-going edges from e.Org, in the dictionary order,
        // updating the winding numbers of each region, and re-linking the mesh
        // edges to match the dictionary ordering (if necessary).
        if (eTopLeft == Mesh.Nil)
        {
            eTopLeft = m.Rprev(R(RegionBelow(regUp))._eUp);
        }

        int regPrev = regUp, reg;
        int ePrev = eTopLeft;
        while (true)
        {
            reg = RegionBelow(regPrev);
            e = Mesh.Sym(R(reg)._eUp);
            if (m.Org(e) != m.Org(ePrev)) break;

            if (m.Onext(e) != ePrev)
            {
                // Unlink e from its current position, and relink below ePrev
                m.Splice(m.Oprev(e), e);
                m.Splice(m.Oprev(ePrev), e);
            }
            // Compute the winding number and "inside" flag for the new regions
            R(reg)._windingNumber = R(regPrev)._windingNumber - m.E(e)._winding;
            R(reg)._inside = Geom.IsWindingInside(_windingRule, R(reg)._windingNumber);

            // Check for two outgoing edges with same slope -- process these
            // before any intersection tests (see example in tessComputeInterior).
            R(regPrev)._dirty = true;
            if (!firstTime && CheckForRightSplice(regPrev))
            {
                m.AddWinding(e, ePrev);
                DeleteRegion(regPrev);
                m.Delete(ePrev);
            }
            firstTime = false;
            regPrev = reg;
            ePrev = e;
        }
        R(regPrev)._dirty = true;
        Debug.Assert(R(regPrev)._windingNumber - m.E(e)._winding == R(reg)._windingNumber);

        if (cleanUp)
        {
            // Check for intersections between newly adjacent edges.
            WalkDirtyRegions(regPrev);
        }
    }

    /// <summary>
    /// Two vertices with identical coordinates are combined into one.
    /// e1.Org is kept, while e2.Org is discarded.
    /// </summary>
    private void SpliceMergeVertices(int e1, int e2)
    {
        _mesh.Splice(e1, e2);
    }

    /// <summary>
    /// Find some weights which describe how the intersection vertex is
    /// a linear combination of "org" and "dest".  Each of the two edges
    /// which generated "isect" is allocated 50% of the weight; each edge
    /// splits the weight between its org and dst according to the
    /// relative distance to "isect".
    /// </summary>
    private void VertexWeights(int isect, int org, int dst, out Real w0, out Real w1)
    {
        var m = _mesh;
        var t1 = Geom.VertL1dist(in m.ST(org), in m.ST(isect));
        var t2 = Geom.VertL1dist(in m.ST(dst), in m.ST(isect));

        w0 = (t2 / (t1 + t2)) / 2.0f;
        w1 = (t1 / (t1 + t2)) / 2.0f;

        ref var vi = ref m.V(isect);
        vi._coords.X += w0 * m.V(org)._coords.X + w1 * m.V(dst)._coords.X;
        vi._coords.Y += w0 * m.V(org)._coords.Y + w1 * m.V(dst)._coords.Y;
        vi._coords.Z += w0 * m.V(org)._coords.Z + w1 * m.V(dst)._coords.Z;
    }

    /// <summary>
    /// We've computed a new intersection point, now we need a "data" pointer
    /// from the user so that we can refer to this new vertex in the
    /// rendering callbacks.
    /// </summary>
    private void GetIntersectData(int isect, int orgUp, int dstUp, int orgLo, int dstLo)
    {
        var m = _mesh;
        m.V(isect)._coords = Vec3.Zero;
        Real w0, w1, w2, w3;
        VertexWeights(isect, orgUp, dstUp, out w0, out w1);
        VertexWeights(isect, orgLo, dstLo, out w2, out w3);

        if (_combineCallback != null)
        {
            m._vertData[isect] = _combineCallback(
                m.V(isect)._coords,
                new object?[] { m._vertData[orgUp], m._vertData[dstUp], m._vertData[orgLo], m._vertData[dstLo] },
                new Real[] { w0, w1, w2, w3 }
            );
        }
    }

    /// <summary>
    /// Check the upper and lower edge of "regUp", to make sure that the
    /// eUp->Org is above eLo, or eLo->Org is below eUp (depending on which
    /// origin is leftmost).
    ///
    /// The main purpose is to splice right-going edges with the same
    /// dest vertex and nearly identical slopes (ie. we can't distinguish
    /// the slopes numerically).  However the splicing can also help us
    /// to recover from numerical errors.  For example, suppose at one
    /// point we checked eUp and eLo, and decided that eUp->Org is barely
    /// above eLo.  Then later, we split eLo into two edges (eg. from
    /// a splice operation like this one).  This can change the result of
    /// our test so that now eUp->Org is incident to eLo, or barely below it.
    /// We must correct this condition to maintain the dictionary invariants.
    ///
    /// One possibility is to check these edges for intersection again
    /// (ie. CheckForIntersect).  This is what we do if possible.  However
    /// CheckForIntersect requires that tess->event lies between eUp and eLo,
    /// so that it has something to fall back on when the intersection
    /// calculation gives us an unusable answer.  So, for those cases where
    /// we can't check for intersection, this routine fixes the problem
    /// by just splicing the offending vertex into the other edge.
    /// This is a guaranteed solution, no matter how degenerate things get.
    /// Basically this is a combinatorial solution to a numerical problem.
    /// </summary>
    private bool CheckForRightSplice(int regUp)
    {
        var m = _mesh;
        int regLo = RegionBelow(regUp);
        int eUp = R(regUp)._eUp;
        int eLo = R(regLo)._eUp;

        if (VertLeq(m.Org(eUp), m.Org(eLo)))
        {
            if (EdgeSign(m.Dst(eLo), m.Org(eUp), m.Org(eLo)) > 0.0f)
            {
                return false;
            }

            // eUp.Org appears to be below eLo
            if (!VertEq(m.Org(eUp), m.Org(eLo)))
            {
                // Splice eUp._Org into eLo
                m.SplitEdge(Mesh.Sym(eLo));
                m.Splice(eUp, m.Oprev(eLo));
                R(regUp)._dirty = R(regLo)._dirty = true;
            }
            else if (m.Org(eUp) != m.Org(eLo))
            {
                // merge the two vertices, discarding eUp.Org
                _pq.Remove(m.V(m.Org(eUp))._pqHandle);
                SpliceMergeVertices(m.Oprev(eLo), eUp);
            }
        }
        else
        {
            if (EdgeSign(m.Dst(eUp), m.Org(eLo), m.Org(eUp)) < 0.0f)
            {
                return false;
            }

            // eLo.Org appears to be above eUp, so splice eLo.Org into eUp
            R(RegionAbove(regUp))._dirty = R(regUp)._dirty = true;
            m.SplitEdge(Mesh.Sym(eUp));
            m.Splice(m.Oprev(eLo), eUp);
        }
        return true;
    }

    /// <summary>
    /// Check the upper and lower edge of "regUp", to make sure that the
    /// eUp->Dst is above eLo, or eLo->Dst is below eUp (depending on which
    /// destination is rightmost).
    ///
    /// Theoretically, this should always be true.  However, splitting an edge
    /// into two pieces can change the results of previous tests.  For example,
    /// suppose at one point we checked eUp and eLo, and decided that eUp->Dst
    /// is barely above eLo.  Then later, we split eLo into two edges (eg. from
    /// a splice operation like this one).  This can change the result of
    /// the test so that now eUp->Dst is incident to eLo, or barely below it.
    /// We must correct this condition to maintain the dictionary invariants
    /// (otherwise new edges might get inserted in the wrong place in the
    /// dictionary, and bad stuff will happen).
    ///
    /// We fix the problem by just splicing the offending vertex into the
    /// other edge.
    /// </summary>
    private bool CheckForLeftSplice(int regUp)
    {
        var m = _mesh;
        int regLo = RegionBelow(regUp);
        int eUp = R(regUp)._eUp;
        int eLo = R(regLo)._eUp;

        Debug.Assert(!VertEq(m.Dst(eUp), m.Dst(eLo)));

        if (VertLeq(m.Dst(eUp), m.Dst(eLo)))
        {
            if (EdgeSign(m.Dst(eUp), m.Dst(eLo), m.Org(eUp)) < 0.0f)
            {
                return false;
            }

            // eLo.Dst is above eUp, so splice eLo.Dst into eUp
            R(RegionAbove(regUp))._dirty = R(regUp)._dirty = true;
            int e = m.SplitEdge(eUp);
            m.Splice(Mesh.Sym(eLo), e);
            m.F(m.Lface(e))._inside = R(regUp)._inside;
        }
        else
        {
            if (EdgeSign(m.Dst(eLo), m.Dst(eUp), m.Org(eLo)) > 0.0f)
            {
                return false;
            }

            // eUp.Dst is below eLo, so splice eUp.Dst into eLo
            R(regUp)._dirty = R(regLo)._dirty = true;
            int e = m.SplitEdge(eLo);
            m.Splice(m.Lnext(eUp), Mesh.Sym(eLo));
            m.F(m.Rface(e))._inside = R(regUp)._inside;
        }
        return true;
    }

    /// <summary>
    /// Check the upper and lower edges of the given region to see if
    /// they intersect.  If so, create the intersection and add it
    /// to the data structures.
    ///
    /// Returns TRUE if adding the new intersection resulted in a recursive
    /// call to AddRightEdges(); in this case all "dirty" regions have been
    /// checked for intersections, and possibly regUp has been deleted.
    /// </summary>
    private bool CheckForIntersect(int regUp)
    {
        var m = _mesh;
        int regLo = RegionBelow(regUp);
        int eUp = R(regUp)._eUp;
        int eLo = R(regLo)._eUp;
        int orgUp = m.Org(eUp);
        int orgLo = m.Org(eLo);
        int dstUp = m.Dst(eUp);
        int dstLo = m.Dst(eLo);

        Debug.Assert(!VertEq(dstLo, dstUp));
        Debug.Assert(EdgeSign(dstUp, _event, orgUp) <= 0.0f);
        Debug.Assert(EdgeSign(dstLo, _event, orgLo) >= 0.0f);
        Debug.Assert(orgUp != _event && orgLo != _event);
        Debug.Assert(!R(regUp)._fixUpperEdge && !R(regLo)._fixUpperEdge);

        if( orgUp == orgLo )
        {
            // right endpoints are the same
            return false;
        }

        var tMinUp = Math.Min(m.ST(orgUp)._t, m.ST(dstUp)._t);
        var tMaxLo = Math.Max(m.ST(orgLo)._t, m.ST(dstLo)._t);
        if( tMinUp > tMaxLo )
        {
            // t ranges do not overlap
            return false;
        }

        if (VertLeq(orgUp, orgLo))
        {
            if (EdgeSign( dstLo, orgUp, orgLo ) > 0.0f)
            {
                return false;
            }
        }
        else
        {
            if (EdgeSign( dstUp, orgLo, orgUp ) < 0.0f)
            {
                return false;
            }
        }

        // At this point the edges intersect, at least marginally

        int isect = m.NewTempVertex();
        Geom.EdgeIntersect(m.ST(dstUp), m.ST(orgUp), m.ST(dstLo), m.ST(orgLo), ref m.ST(isect));
        // The following properties are guaranteed:
        Debug.Assert(Math.Min(m.ST(orgUp)._t, m.ST(dstUp)._t) <= m.ST(isect)._t);
        Debug.Assert(m.ST(isect)._t <= Math.Max(m.ST(orgLo)._t, m.ST(dstLo)._t));
        Debug.Assert(Math.Min(m.ST(dstLo)._s, m.ST(dstUp)._s) <= m.ST(isect)._s);
        Debug.Assert(m.ST(isect)._s <= Math.Max(m.ST(orgLo)._s, m.ST(orgUp)._s));

        if (VertLeq(isect, _event))
        {
            // The intersection point lies slightly to the left of the sweep line,
            // so move it until it's slightly to the right of the sweep line.
            // (If we had perfect numerical precision, this would never happen
            // in the first place). The easiest and safest thing to do is
            // replace the intersection by tess._event.
            m.ST(isect)._s = m.ST(_event)._s;
            m.ST(isect)._t = m.ST(_event)._t;
        }
        // Similarly, if the computed intersection lies to the right of the
        // rightmost origin (which should rarely happen), it can cause
        // unbelievable inefficiency on sufficiently degenerate inputs.
        // (If you have the test program, try running test54.d with the
        // "X zoom" option turned on).
        int orgMin = VertLeq(orgUp, orgLo) ? orgUp : orgLo;
        if (VertLeq(orgMin, isect))
        {
            m.ST(isect)._s = m.ST(orgMin)._s;
            m.ST(isect)._t = m.ST(orgMin)._t;
        }

        if (VertEq(isect, orgUp) || VertEq(isect, orgLo))
        {
            // Easy case -- intersection at one of the right endpoints
            CheckForRightSplice(regUp);
            m.FreeTempVertex(isect);
            return false;
        }

        if (   (! VertEq(dstUp, _event)
            && EdgeSign(dstUp, _event, isect) >= 0.0f)
            || (! VertEq(dstLo, _event)
            && EdgeSign(dstLo, _event, isect) <= 0.0f))
        {
            // Very unusual -- the new upper or lower edge would pass on the
            // wrong side of the sweep event, or through it. This can happen
            // due to very small numerical errors in the intersection calculation.
            if (dstLo == _event)
            {
                // Splice dstLo into eUp, and process the new region(s)
                m.SplitEdge(Mesh.Sym(eUp));
                m.Splice(Mesh.Sym(eLo), eUp);
                regUp = TopLeftRegion(regUp);
                eUp = R(RegionBelow(regUp))._eUp;
                FinishLeftRegions(RegionBelow(regUp), regLo);
                AddRightEdges(regUp, m.Oprev(eUp), eUp, eUp, true);
                m.FreeTempVertex(isect);
                return true;
            }
            if( dstUp == _event ) {
                /* Splice dstUp into eLo, and process the new region(s) */
                m.SplitEdge(Mesh.Sym(eLo));
                m.Splice(m.Lnext(eUp), m.Oprev(eLo));
                regLo = regUp;
                regUp = TopRightRegion(regUp);
                int e = m.Rprev(R(RegionBelow(regUp))._eUp);
                R(regLo)._eUp = m.Oprev(eLo);
                eLo = FinishLeftRegions(regLo, Mesh.Nil);
                AddRightEdges(regUp, m.Onext(eLo), m.Rprev(eUp), e, true);
                m.FreeTempVertex(isect);
                return true;
            }
            // Special case: called from ConnectRightVertex. If either
            // edge passes on the wrong side of tess._event, split it
            // (and wait for ConnectRightVertex to splice it appropriately).
            if (EdgeSign( dstUp, _event, isect ) >= 0.0f)
            {
                R(RegionAbove(regUp))._dirty = R(regUp)._dirty = true;
                m.SplitEdge(Mesh.Sym(eUp));
                m.ST(m.Org(eUp))._s = m.ST(_event)._s;
                m.ST(m.Org(eUp))._t = m.ST(_event)._t;
            }
            if (EdgeSign(dstLo, _event, isect) <= 0.0f)
            {
                R(regUp)._dirty = R(regLo)._dirty = true;
                m.SplitEdge(Mesh.Sym(eLo));
                m.ST(m.Org(eLo))._s = m.ST(_event)._s;
                m.ST(m.Org(eLo))._t = m.ST(_event)._t;
            }
            // leave the rest for ConnectRightVertex
            m.FreeTempVertex(isect);
            return false;
        }

        // General case -- split both edges, splice into new vertex.
        // When we do the splice operation, the order of the arguments is
        // arbitrary as far as correctness goes. However, when the operation
        // creates a new face, the work done is proportional to the size of
        // the new face.  We expect the faces in the processed part of
        // the mesh (ie. eUp._Lface) to be smaller than the faces in the
        // unprocessed original contours (which will be eLo._Oprev._Lface).
        m.SplitEdge(Mesh.Sym(eUp));
        m.SplitEdge(Mesh.Sym(eLo));
        m.Splice(m.Oprev(eLo), eUp);
        m.ST(m.Org(eUp))._s = m.ST(isect)._s;
        m.ST(m.Org(eUp))._t = m.ST(isect)._t;
        m.FreeTempVertex(isect);
        int handle = _pq.Insert(m.Org(eUp));
        m.V(m.Org(eUp))._pqHandle = handle;
        if (handle == PriorityHeap.InvalidHandle)
        {
            throw new InvalidOperationException("PQHandle should not be invalid");
        }
        GetIntersectData(m.Org(eUp), orgUp, dstUp, orgLo, dstLo);
        R(RegionAbove(regUp))._dirty = R(regUp)._dirty = R(regLo)._dirty = true;
        return false;
    }

    /// <summary>
    /// When the upper or lower edge of any region changes, the region is
    /// marked "dirty".  This routine walks through all the dirty regions
    /// and makes sure that the dictionary invariants are satisfied
    /// (see the comments at the beginning of this file).  Of course
    /// new dirty regions can be created as we make changes to restore
    /// the invariants.
    /// </summary>
    private void WalkDirtyRegions(int regUp)
    {
        var m = _mesh;
        int regLo = RegionBelow(regUp);
        int eUp, eLo;

        while (true)
        {
            // Find the lowest dirty region (we walk from the bottom up).
            while (R(regLo)._dirty)
            {
                regUp = regLo;
                regLo = RegionBelow(regLo);
            }
            if (!R(regUp)._dirty)
            {
                regLo = regUp;
                regUp = RegionAbove( regUp );
                if(regUp == Mesh.Nil || !R(regUp)._dirty)
                {
                    // We've walked all the dirty regions
                    return;
                }
            }
            R(regUp)._dirty = false;
            eUp = R(regUp)._eUp;
            eLo = R(regLo)._eUp;

            if (m.Dst(eUp) != m.Dst(eLo))
            {
                // Check that the edge ordering is obeyed at the Dst vertices.
                if (CheckForLeftSplice(regUp))
                {

                    // If the upper or lower edge was marked fixUpperEdge, then
                    // we no longer need it (since these edges are needed only for
                    // vertices which otherwise have no right-going edges).
                    if (R(regLo)._fixUpperEdge)
                    {
                        DeleteRegion(regLo);
                        m.Delete(eLo);
                        regLo = RegionBelow(regUp);
                        eLo = R(regLo)._eUp;
                    }
                    else if( R(regUp)._fixUpperEdge )
                    {
                        DeleteRegion(regUp);
                        m.Delete(eUp);
                        regUp = RegionAbove(regLo);
                        eUp = R(regUp)._eUp;
                    }
                }
            }
            if (m.Org(eUp) != m.Org(eLo))
            {
                if(    m.Dst(eUp) != m.Dst(eLo)
                    && ! R(regUp)._fixUpperEdge && ! R(regLo)._fixUpperEdge
                    && (m.Dst(eUp) == _event || m.Dst(eLo) == _event) )
                {
                    // When all else fails in CheckForIntersect(), it uses tess._event
                    // as the intersection location. To make this possible, it requires
                    // that tess._event lie between the upper and lower edges, and also
                    // that neither of these is marked fixUpperEdge (since in the worst
                    // case it might splice one of these edges into tess.event, and
                    // violate the invariant that fixable edges are the only right-going
                    // edge from their associated vertex).
                    if (CheckForIntersect(regUp))
                    {
                        // WalkDirtyRegions() was called recursively; we're done
                        return;
                    }
                }
                else
                {
                    // Even though we can't use CheckForIntersect(), the Org vertices
                    // may violate the dictionary edge ordering. Check and correct this.
                    CheckForRightSplice(regUp);
                }
            }
            if (m.Org(eUp) == m.Org(eLo) && m.Dst(eUp) == m.Dst(eLo))
            {
                // A degenerate loop consisting of only two edges -- delete it.
                m.AddWinding(eLo, eUp);
                DeleteRegion(regUp);
                m.Delete(eUp);
                regUp = RegionAbove(regLo);
            }
        }
    }

    /// <summary>
    /// Purpose: connect a "right" vertex vEvent (one where all edges go left)
    /// to the unprocessed portion of the mesh.  Since there are no right-going
    /// edges, two regions (one above vEvent and one below) are being merged
    /// into one.  "regUp" is the upper of these two regions.
    ///
    /// There are two reasons for doing this (adding a right-going edge):
    ///  - if the two regions being merged are "inside", we must add an edge
    ///    to keep them separated (the combined region would not be monotone).
    ///  - in any case, we must leave some record of vEvent in the dictionary,
    ///    so that we can merge vEvent with features that we have not seen yet.
    ///    For example, maybe there is a vertical edge which passes just to
    ///    the right of vEvent; we would like to splice vEvent into this edge.
    ///
    /// However, we don't want to connect vEvent to just any vertex.  We don't
    /// want the new edge to cross any other edges; otherwise we will create
    /// intersection vertices even when the input data had no self-intersections.
    /// (This is a bad thing; if the user's input data has no intersections,
    /// we don't want to generate any false intersections ourselves.)
    ///
    /// Our eventual goal is to connect vEvent to the leftmost unprocessed
    /// vertex of the combined region (the union of regUp and regLo).
    /// But because of unseen vertices with all right-going edges, and also
    /// new vertices which may be created by edge intersections, we don't
    /// know where that leftmost unprocessed vertex is.  In the meantime, we
    /// connect vEvent to the closest vertex of either chain, and mark the region
    /// as "fixUpperEdge".  This flag says to delete and reconnect this edge
    /// to the next processed vertex on the boundary of the combined region.
    /// Quite possibly the vertex we connected to will turn out to be the
    /// closest one, in which case we won't need to make any changes.
    /// </summary>
    private void ConnectRightVertex(int regUp, int eBottomLeft)
    {
        var m = _mesh;
        int eTopLeft = m.Onext(eBottomLeft);
        int regLo = RegionBelow(regUp);
        int eUp = R(regUp)._eUp;
        int eLo = R(regLo)._eUp;
        bool degenerate = false;

        if (m.Dst(eUp) != m.Dst(eLo))
        {
            CheckForIntersect(regUp);
        }

        // Possible new degeneracies: upper or lower edge of regUp may pass
        // through vEvent, or may coincide with new intersection vertex
        if (VertEq(m.Org(eUp), _event))
        {
            m.Splice(m.Oprev(eTopLeft), eUp);
            regUp = TopLeftRegion(regUp);
            eTopLeft = R(RegionBelow(regUp))._eUp;
            FinishLeftRegions(RegionBelow(regUp), regLo);
            degenerate = true;
        }
        if (VertEq(m.Org(eLo), _event))
        {
            m.Splice(eBottomLeft, m.Oprev(eLo));
            eBottomLeft = FinishLeftRegions(regLo, Mesh.Nil);
            degenerate = true;
        }
        if (degenerate)
        {
            AddRightEdges(regUp, m.Onext(eBottomLeft), eTopLeft, eTopLeft, true);
            return;
        }

        // Non-degenerate situation -- need to add a temporary, fixable edge.
        // Connect to the closer of eLo.Org, eUp.Org.
        int eNew;
        if (VertLeq(m.Org(eLo), m.Org(eUp)))
        {
            eNew = m.Oprev(eLo);
        }
        else
        {
            eNew = eUp;
        }
        eNew = m.Connect(m.Lprev(eBottomLeft), eNew);

        // Prevent cleanup, otherwise eNew might disappear before we've even
        // had a chance to mark it as a temporary edge.
        AddRightEdges(regUp, eNew, m.Onext(eNew), m.Onext(eNew), false);
        R(m.E(Mesh.Sym(eNew))._activeRegion)._fixUpperEdge = true;
        WalkDirtyRegions(regUp);
    }

    /// <summary>
    /// The event vertex lies exactly on an already-processed edge or vertex.
    /// Adding the new vertex involves splicing it into the already-processed
    /// part of the mesh.
    /// </summary>
    private void ConnectLeftDegenerate(int regUp, int vEvent)
    {
        var m = _mesh;
        int e = R(regUp)._eUp;
        if (VertEq(m.Org(e), vEvent))
        {
            // e.Org is an unprocessed vertex - just combine them, and wait
            // for e.Org to be pulled from the queue
            // C# : in the C version, there is a flag but it was never implemented
            // the vertices are before beginning the tessellation
            throw new InvalidOperationException("Vertices should have been merged before");
        }

        if (!VertEq(m.Dst(e), vEvent))
        {
            // General case -- splice vEvent into edge e which passes through it
            m.SplitEdge(Mesh.Sym(e));
            if (R(regUp)._fixUpperEdge)
            {
                // This edge was fixable -- delete unused portion of original edge
                m.Delete(m.Onext(e));
                R(regUp)._fixUpperEdge = false;
            }
            m.Splice(m.V(vEvent)._anEdge, e);
            SweepEvent(vEvent);	// recurse
            return;
        }

        // See above
        throw new InvalidOperationException("Vertices should have been merged before");
    }

    /// <summary>
    /// Purpose: connect a "left" vertex (one where both edges go right)
    /// to the processed portion of the mesh.  Let R be the active region
    /// containing vEvent, and let U and L be the upper and lower edge
    /// chains of R.  There are two possibilities:
    ///
    /// - the normal case: split R into two regions, by connecting vEvent to
    ///   the rightmost vertex of U or L lying to the left of the sweep line
    ///
    /// - the degenerate case: if vEvent is close enough to U or L, we
    ///   merge vEvent into that edge chain.  The subcases are:
    ///     - merging with the rightmost vertex of U or L
    ///     - merging with the active edge of U or L
    ///     - merging with an already-processed portion of U or L
    /// </summary>
    private void ConnectLeftVertex(int vEvent)
    {
        var m = _mesh;

        // Get a pointer to the active region containing vEvent.
        // The scratch region is only used as a search key and never enters the
        // dictionary, so one permanent arena slot is reserved for it.
        if (_scratchRegion == Mesh.Nil)
        {
            _scratchRegion = NewRegion();
        }
        R(_scratchRegion)._eUp = Mesh.Sym(m.V(vEvent)._anEdge);
        int regUp = _dict.Key(_dict.Find(_scratchRegion));
        R(_scratchRegion)._eUp = Mesh.Nil;
        int regLo = RegionBelow(regUp);
        if (regLo == Mesh.Nil)
        {
            // This may happen if the input polygon is coplanar.
            return;
        }
        int eUp = R(regUp)._eUp;
        int eLo = R(regLo)._eUp;

        // Try merging with U or L first
        if (EdgeSign(m.Dst(eUp), vEvent, m.Org(eUp)) == 0.0f)
        {
            ConnectLeftDegenerate(regUp, vEvent);
            return;
        }

        // Connect vEvent to rightmost processed vertex of either chain.
        // e._Dst is the vertex that we will connect to vEvent.
        int reg = VertLeq(m.Dst(eLo), m.Dst(eUp)) ? regUp : regLo;

        if (R(regUp)._inside || R(reg)._fixUpperEdge)
        {
            int eNew;
            if (reg == regUp)
            {
                eNew = m.Connect(Mesh.Sym(m.V(vEvent)._anEdge), m.Lnext(eUp));
            }
            else
            {
                eNew = Mesh.Sym(m.Connect(m.Dnext(eLo), m.V(vEvent)._anEdge));
            }
            if (R(reg)._fixUpperEdge)
            {
                FixUpperEdge(reg, eNew);
            }
            else
            {
                ComputeWinding(AddRegionBelow(regUp, eNew));
            }
            SweepEvent(vEvent);
        }
        else
        {
            // The new vertex is in a region which does not belong to the polygon.
            // We don't need to connect this vertex to the rest of the mesh.
            AddRightEdges(regUp, m.V(vEvent)._anEdge, m.V(vEvent)._anEdge, Mesh.Nil, true);
        }
    }

    /// <summary>
    /// Does everything necessary when the sweep line crosses a vertex.
    /// Updates the mesh and the edge dictionary.
    /// </summary>
    private void SweepEvent(int vEvent)
    {
        var m = _mesh;
        _event = vEvent;

        // Check if this vertex is the right endpoint of an edge that is
        // already in the dictionary. In this case we don't need to waste
        // time searching for the location to insert new edges.
        int e = m.V(vEvent)._anEdge;
        while (m.E(e)._activeRegion == Mesh.Nil)
        {
            e = m.Onext(e);
            if (e == m.V(vEvent)._anEdge)
            {
                // All edges go right -- not incident to any processed edges
                ConnectLeftVertex(vEvent);
                return;
            }
        }

        // Processing consists of two phases: first we "finish" all the
        // active regions where both the upper and lower edges terminate
        // at vEvent (ie. vEvent is closing off these regions).
        // We mark these faces "inside" or "outside" the polygon according
        // to their winding number, and delete the edges from the dictionary.
        // This takes care of all the left-going edges from vEvent.
        int regUp = TopLeftRegion(m.E(e)._activeRegion);
        int reg = RegionBelow(regUp);
        int eTopLeft = R(reg)._eUp;
        int eBottomLeft = FinishLeftRegions(reg, Mesh.Nil);

        // Next we process all the right-going edges from vEvent. This
        // involves adding the edges to the dictionary, and creating the
        // associated "active regions" which record information about the
        // regions between adjacent dictionary edges.
        if (m.Onext(eBottomLeft) == eTopLeft)
        {
            // No right-going edges -- add a temporary "fixable" edge
            ConnectRightVertex(regUp, eBottomLeft);
        }
        else
        {
            AddRightEdges(regUp, m.Onext(eBottomLeft), eTopLeft, eTopLeft, true);
        }
    }

    /// <summary>
    /// Make the sentinel coordinates big enough that they will never be
    /// merged with real input features.
    ///
    /// We add two sentinel edges above and below all other edges,
    /// to avoid special cases at the top and bottom.
    /// </summary>
    private void AddSentinel(Real smin, Real smax, Real t)
    {
        var m = _mesh;
        int e = m.MakeEdge();
        m.ST(m.Org(e))._s = smax;
        m.ST(m.Org(e))._t = t;
        m.ST(m.Dst(e))._s = smin;
        m.ST(m.Dst(e))._t = t;
        _event = m.Dst(e); // initialize it

        int reg = NewRegion();
        R(reg)._eUp = e;
        R(reg)._windingNumber = 0;
        R(reg)._inside = false;
        R(reg)._fixUpperEdge = false;
        R(reg)._sentinel = true;
        R(reg)._dirty = false;
        R(reg)._nodeUp = _dict.Insert(reg);
    }

    /// <summary>
    /// We maintain an ordering of edge intersections with the sweep line.
    /// This order is maintained in a dynamic dictionary.
    /// </summary>
    private void InitEdgeDict()
    {
        if (_dict == null)
        {
            _dict = new Dict(this);
        }
        else
        {
            _dict.Init();
        }

        AddSentinel(-SentinelCoord, SentinelCoord, -SentinelCoord);
        AddSentinel(-SentinelCoord, SentinelCoord, +SentinelCoord);
    }

    private void DoneEdgeDict()
    {
        int fixedEdges = 0;

        int reg;
        while ((reg = _dict.Key(_dict.Min())) != Mesh.Nil)
        {
            // At the end of all processing, the dictionary should contain
            // only the two sentinel edges, plus at most one "fixable" edge
            // created by ConnectRightVertex().
            if (!R(reg)._sentinel)
            {
                Debug.Assert(R(reg)._fixUpperEdge);
                Debug.Assert(++fixedEdges == 1);
            }
            Debug.Assert(R(reg)._windingNumber == 0);
            DeleteRegion(reg);
        }

        Debug.Assert(_dict.Empty);
        _dict.Reset();
    }

    /// <summary>
    /// Remove zero-length edges, and contours with fewer than 3 vertices.
    /// </summary>
    private void RemoveDegenerateEdges()
    {
        var m = _mesh;
        int eHead = Mesh.EHead, e, eNext, eLnext;

        for (e = m.E(eHead)._next; e != eHead; e = eNext)
        {
            eNext = m.E(e)._next;
            eLnext = m.Lnext(e);

            if (VertEq(m.Org(e), m.Dst(e)) && m.Lnext(m.Lnext(e)) != e)
            {
                // Zero-length edge, contour has at least 3 edges

                SpliceMergeVertices(eLnext, e);	// deletes e.Org
                m.Delete(e); // e is a self-loop
                e = eLnext;
                eLnext = m.Lnext(e);
            }
            if (m.Lnext(eLnext) == e)
            {
                // Degenerate contour (one or two edges)

                if (eLnext != e)
                {
                    if (eLnext == eNext || eLnext == (eNext ^ 1))
                    {
                        eNext = m.E(eNext)._next;
                    }
                    m.Delete(eLnext);
                }
                if (e == eNext || e == (eNext ^ 1))
                {
                    eNext = m.E(eNext)._next;
                }
                m.Delete(e);
            }
        }
    }

    /// <summary>
    /// Insert all vertices into the priority queue which determines the
    /// order in which vertices cross the sweep line.
    /// </summary>
    private void InitPriorityQ()
    {
        var m = _mesh;
        int v;
        int vertexCount = 0;

        for (v = m.V(Mesh.VHead)._next; v != Mesh.VHead; v = m.V(v)._next)
        {
            vertexCount++;
        }
        // Make sure there is enough space for sentinels.
        vertexCount += 8;

        if (_pq == null)
        {
            _pq = new PriorityQueue(_mesh, vertexCount);
        }
        else
        {
            _pq.Reset(vertexCount);
        }

        for (v = m.V(Mesh.VHead)._next; v != Mesh.VHead; v = m.V(v)._next)
        {
            int handle = _pq.Insert(v);
            m.V(v)._pqHandle = handle;
            if (handle == PriorityHeap.InvalidHandle)
            {
                throw new InvalidOperationException("PQHandle should not be invalid");
            }
        }
        _pq.Init();
    }

    private void DonePriorityQ()
    {
        Debug.Assert(_pq.Empty);
    }

    /// <summary>
    /// Delete any degenerate faces with only two edges.  WalkDirtyRegions()
    /// will catch almost all of these, but it won't catch degenerate faces
    /// produced by splice operations on already-processed edges.
    /// The two places this can happen are in FinishLeftRegions(), when
    /// we splice in a "temporary" edge produced by ConnectRightVertex(),
    /// and in CheckForLeftSplice(), where we splice already-processed
    /// edges to ensure that our dictionary invariants are not violated
    /// by numerical errors.
    ///
    /// In both these cases it is *very* dangerous to delete the offending
    /// edge at the time, since one of the routines further up the stack
    /// will sometimes be keeping a pointer to that edge.
    /// </summary>
    private void RemoveDegenerateFaces()
    {
        var m = _mesh;
        int f, fNext;
        int e;

        for (f = m.F(Mesh.FHead)._next; f != Mesh.FHead; f = fNext)
        {
            fNext = m.F(f)._next;
            e = m.F(f)._anEdge;
            Debug.Assert(m.Lnext(e) != e);

            if (m.Lnext(m.Lnext(e)) == e)
            {
                // A face with only two edges
                m.AddWinding(m.Onext(e), e);
                m.Delete(e);
            }
        }
    }

    /// <summary>
    /// ComputeInterior computes the planar arrangement specified
    /// by the given contours, and further subdivides this arrangement
    /// into regions.  Each region is marked "inside" if it belongs
    /// to the polygon, according to the rule given by windingRule.
    /// Each interior region is guaranteed to be monotone.
    /// </summary>
    protected void ComputeInterior()
    {
        var m = _mesh;

        // Each vertex defines an event for our sweep line. Start by inserting
        // all the vertices in a priority queue. Events are processed in
        // lexicographic order, ie.
        //
        // e1 < e2  iff  e1.x < e2.x || (e1.x == e2.x && e1.y < e2.y)
        RemoveDegenerateEdges();
        InitPriorityQ();
        RemoveDegenerateFaces();
        InitEdgeDict();

        int v, vNext;
        while ((v = _pq.ExtractMin()) != Mesh.Nil)
        {
            while (true)
            {
                vNext = _pq.Minimum();
                if (vNext == Mesh.Nil || !VertEq(vNext, v))
                {
                    break;
                }

                // Merge together all vertices at exactly the same location.
                // This is more efficient than processing them one at a time,
                // simplifies the code (see ConnectLeftDegenerate), and is also
                // important for correct handling of certain degenerate cases.
                // For example, suppose there are two identical edges A and B
                // that belong to different contours (so without this code they would
                // be processed by separate sweep events). Suppose another edge C
                // crosses A and B from above. When A is processed, we split it
                // at its intersection point with C. However this also splits C,
                // so when we insert B we may compute a slightly different
                // intersection point. This might leave two edges with a small
                // gap between them. This kind of error is especially obvious
                // when using boundary extraction (BoundaryOnly).
                vNext = _pq.ExtractMin();
                SpliceMergeVertices(m.V(v)._anEdge, m.V(vNext)._anEdge);
            }
            SweepEvent(v);
        }

        DoneEdgeDict();
        DonePriorityQ();

        RemoveDegenerateFaces();
        _mesh.Check();
    }
}
