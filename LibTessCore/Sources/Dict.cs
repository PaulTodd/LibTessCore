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
using System.Numerics;
using System.Runtime.CompilerServices;

#if DOUBLE
namespace LibTessCore.Double;
#else
namespace LibTessCore;
#endif

/// <summary>
/// The sweep-line edge dictionary: an ordered circular list of active regions,
/// ordered by <see cref="Tess.EdgeLeq"/>. Nodes are index records in a small
/// arena; keys are active-region indices, with <see cref="Mesh.Nil"/> marking
/// the head sentinel.
///
/// The base list (level 0) is exactly the classic structure: InsertBefore
/// splices at a caller-located position, Remove unlinks in O(1), and the
/// sweep's Prev/Next walks run on it directly. On top of it, a deterministic
/// skip-list index (levels 1..MaxTower, doubly linked, promotion decided by
/// the trailing ones of an insertion counter rather than a random source)
/// accelerates <see cref="Find"/> from a full bottom-up scan — measured at
/// ~148 comparator calls per search on the corpus — to a logarithmic descent.
/// The final approach of every search runs on level 0 with the same
/// comparator, so under a consistent ordering it lands on the node the
/// classic scan returned; the exact-output snapshot suite is the gate for
/// that claim.
/// </summary>
internal sealed class Dict
{
    // Levels 1..MaxTower live in towers; level 0 is NodeRec._prev/_next.
    // 2^13 concurrent regions is far beyond anything real input produces.
    private const int MaxTower = 12;
    private const int TowerStride = MaxTower * 2;        // (next, prev) per level

    private struct NodeRec
    {
        internal int _key;
        internal int _prev, _next;
        internal int _tower;                             // tower slot, Nil for height-1 nodes
    }

    private NodeRec[] _nodes = new NodeRec[64];
    private int _count;
    private int _free = Mesh.Nil;

    // Tower arena: fixed-stride slots of per-level (next, prev) node ids plus
    // a level count. The head sentinel owns a full-height tower for as long
    // as the dictionary lives. The free list threads through the first int
    // of a slot.
    private int[] _towerLinks = Array.Empty<int>();
    private byte[] _towerLevels = Array.Empty<byte>();
    private int _towerCount;
    private int _towerFree = Mesh.Nil;

    // Deterministic promotion source: the count of trailing ones of the
    // counter gives P(levels > k) = 2^-k, and resetting it per Init keeps
    // every run over the same input identical.
    private uint _promotions;

    private readonly Tess _tess;
    private int _head = Mesh.Nil;

    public bool Empty => _nodes[_head]._next == _head;

    public Dict(Tess tess)
    {
        _tess = tess;

        Init();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Key(int node) => _nodes[node]._key;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Prev(int node) => _nodes[node]._prev;
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public int Next(int node) => _nodes[node]._next;

    // ---- index-level plumbing ---------------------------------------------

    /// <summary>Number of lists the node participates in (1 = level 0 only).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private int LevelsOf(int node)
    {
        int tower = _nodes[node]._tower;
        return tower == Mesh.Nil ? 1 : _towerLevels[tower];
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref int TowerNext(int node, int level) => ref _towerLinks[_nodes[node]._tower * TowerStride + (level - 1) * 2];

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private ref int TowerPrev(int node, int level) => ref _towerLinks[_nodes[node]._tower * TowerStride + (level - 1) * 2 + 1];

    private int NewTower(int levels)
    {
        int t = _towerFree;
        if (t != Mesh.Nil)
        {
            _towerFree = _towerLinks[t * TowerStride];
        }
        else
        {
            if (_towerCount == _towerLevels.Length)
            {
                int newSize = checked(Math.Max(16, _towerLevels.Length * 2));
                Array.Resize(ref _towerLinks, newSize * TowerStride);
                Array.Resize(ref _towerLevels, newSize);
            }
            t = _towerCount++;
        }
        _towerLevels[t] = (byte)levels;
        return t;
    }

    private void FreeTower(int t)
    {
        _towerLinks[t * TowerStride] = _towerFree;
        _towerFree = t;
    }

    // ---- node arena ---------------------------------------------------------

    private int NewNode()
    {
        int n = _free;
        if (n != Mesh.Nil)
        {
            _free = _nodes[n]._next;
        }
        else
        {
            if (_count == _nodes.Length)
            {
                Array.Resize(ref _nodes, checked(_nodes.Length * 2));
            }
            n = _count++;
        }
        _nodes[n] = default;
        _nodes[n]._tower = Mesh.Nil;
        return n;
    }

    private void FreeNode(int n)
    {
        _nodes[n]._next = _free;
        _free = n;
    }

    public void Init()
    {
        _towerCount = 0;
        _towerFree = Mesh.Nil;
        _promotions = 0;

        _head = NewNode();
        _nodes[_head]._key = Mesh.Nil;
        _nodes[_head]._prev = _head;
        _nodes[_head]._next = _head;

        // The head participates in every level, circularly, so an empty level
        // is one whose head links point back at the head.
        _nodes[_head]._tower = NewTower(MaxTower + 1);
        for (int level = 1; level <= MaxTower; level++)
        {
            TowerNext(_head, level) = _head;
            TowerPrev(_head, level) = _head;
        }
    }

    public void Reset()
    {
        FreeNode(_head);
        _head = Mesh.Nil;
    }

    public int Insert(int key)
    {
        return InsertBefore(_head, key);
    }

    public int InsertBefore(int node, int key)
    {
        // The level-0 placement is the classic walk, comparisons and all.
        do {
            node = _nodes[node]._prev;
        } while (_nodes[node]._key != Mesh.Nil && !_tess.EdgeLeq(_nodes[node]._key, key));

        int newNode = NewNode();
        _nodes[newNode]._key = key;
        _nodes[newNode]._next = _nodes[node]._next;
        _nodes[_nodes[node]._next]._prev = newNode;
        _nodes[newNode]._prev = node;
        _nodes[node]._next = newNode;

        // Promote deterministically and splice into the index levels. The
        // level-k predecessor is found by walking level k-1 leftward — an
        // expected two hops, because half the nodes on level k-1 are on
        // level k as well. The full-height head terminates every walk.
        int levels = 1 + BitOperations.TrailingZeroCount(~++_promotions);
        if (levels > 1)
        {
            if (levels > MaxTower + 1)
            {
                levels = MaxTower + 1;
            }
            _nodes[newNode]._tower = NewTower(levels);

            int left = _nodes[newNode]._prev;
            for (int level = 1; level < levels; level++)
            {
                while (LevelsOf(left) <= level)
                {
                    left = level == 1 ? _nodes[left]._prev : TowerPrev(left, level - 1);
                }
                int right = TowerNext(left, level);
                TowerNext(newNode, level) = right;
                TowerPrev(newNode, level) = left;
                TowerNext(left, level) = newNode;
                TowerPrev(right, level) = newNode;
            }
        }

        return newNode;
    }

    public int Find(int key)
    {
        _tess.PrepareEdgeLeqFixed(key);

        // Descend the index: at each level, advance while the next node is
        // still strictly below the key, then drop. The level-0 finish is the
        // classic bottom-up scan, just started from the located predecessor
        // instead of the head sentinel.
        int node = _head;
        for (int level = MaxTower; level >= 1; level--)
        {
            int next = TowerNext(node, level);
            while (next != _head && !_tess.EdgeLeqFixed(_nodes[next]._key))
            {
                node = next;
                next = TowerNext(node, level);
            }
        }
        do {
            node = _nodes[node]._next;
        } while (_nodes[node]._key != Mesh.Nil && !_tess.EdgeLeqFixed(_nodes[node]._key));
        return node;
    }

    public int Min()
    {
        return _nodes[_head]._next;
    }

    public void Remove(int node)
    {
        int tower = _nodes[node]._tower;
        if (tower != Mesh.Nil)
        {
            for (int level = _towerLevels[tower] - 1; level >= 1; level--)
            {
                int prev = TowerPrev(node, level);
                int next = TowerNext(node, level);
                TowerNext(prev, level) = next;
                TowerPrev(next, level) = prev;
            }
            FreeTower(tower);
            _nodes[node]._tower = Mesh.Nil;
        }
        _nodes[_nodes[node]._next]._prev = _nodes[node]._prev;
        _nodes[_nodes[node]._prev]._next = _nodes[node]._next;
        FreeNode(node);
    }
}
