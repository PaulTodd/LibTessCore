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

#if DOUBLE
namespace LibTessCore.Double;
#else
namespace LibTessCore;
#endif

/// <summary>
/// The sweep event queue over vertex indices: vertices known up front are
/// pre-sorted in one batch (deterministic randomized quicksort), vertices
/// discovered later (edge intersections) go into the handle-based
/// <see cref="PriorityHeap"/>. ExtractMin merges the two sources.
/// Handles: negative = sorted array slot (assigned by Init), positive = heap handle.
/// </summary>
internal sealed class PriorityQueue
{
    private readonly Mesh _mesh;
    private readonly PriorityHeap _heap;
    private int[] _keys;

    private int _size, _max;
    private bool _initialized;

    public bool Empty => _size == 0 && _heap.Empty;

    public PriorityQueue(Mesh mesh, int initialSize)
    {
        _mesh = mesh;
        // The heap only ever holds vertices discovered after Init (edge
        // intersections), which is a small fraction of the input. Start it
        // small and let it grow; sizing it at initialSize wasted two
        // arrays of that length per tessellation.
        _heap = new PriorityHeap(mesh, Math.Clamp(initialSize, 1, 32));

        _keys = new int[initialSize];

        _size = 0;
        _max = initialSize;
        _initialized = false;
    }

    /// <summary>
    /// Prepares a previously used queue for a new tessellation. Without this,
    /// a reused queue kept its initialized flag, which silently routed every
    /// vertex through the heap (one FloatUp per insert plus a redundant
    /// heapify) instead of the much faster batch quicksort — and heap
    /// extraction order breaks coordinate ties differently, so a reused
    /// tessellator produced differently-ordered (though equally valid) output
    /// than a fresh one. After Reset both paths behave identically.
    /// </summary>
    public void Reset(int initialSize)
    {
        _size = 0;
        _initialized = false;
        if (_keys.Length < initialSize)
        {
            // Keep geometric slack for a sequence of gradually growing inputs.
            // Old contents are garbage; a fresh array beats resize-and-copy.
            _keys = new int[Mesh.GrownSize(_keys.Length, initialSize, 8)];
        }
        _max = _keys.Length;
        _heap.Reset();
    }

    struct StackItem
    {
        internal int p, r;
    }

    static void Swap(ref int a, ref int b) => (a, b) = (b, a);

    public void Init()
    {
        var st = _mesh._st;
        // Explicit quicksort stack. The loop always continues into the smaller
        // partition and pushes the larger, so the ranges on the stack at least
        // halve going up: depth is bounded by log2(n) + 1 <= 32 for any int
        // range, and 64 stack slots therefore always suffice. Lives on the
        // machine stack; the growth below is an unreachable safety net.
        Span<StackItem> stack = stackalloc StackItem[64];
        int sp = 0;
        int p, r, i, j, piv;
        uint seed = 2016473283;

        p = 0;
        r = _size - 1;

        // Sort the vertex ids themselves. The partitioning, pivot selection
        // and swaps match the former indirect sort exactly, including ties.
        // Assign handles afterwards so deletions can address the sorted slots
        // directly, without retaining a second array of original positions.

        stack[sp++] = new StackItem { p = p, r = r };
        while (sp > 0)
        {
            var top = stack[--sp];
            p = top.p;
            r = top.r;

            while (r > p + 10)
            {
                seed = seed * 1539415821 + 1;
                i = p + (int)(seed % (r - p + 1));
                piv = _keys[i];
                _keys[i] = _keys[p];
                _keys[p] = piv;
                i = p - 1;
                j = r + 1;
                do {
                    do { ++i; } while (!Geom.VertLeq(in st[_keys[i]], in st[piv]));
                    do { --j; } while (!Geom.VertLeq(in st[piv], in st[_keys[j]]));
                    Swap(ref _keys[i], ref _keys[j]);
                } while (i < j);
                Swap(ref _keys[i], ref _keys[j]);
                if (sp == stack.Length)
                {
                    var bigger = new StackItem[checked(stack.Length * 2)];
                    stack.CopyTo(bigger);
                    stack = bigger;
                }
                if (i - p < r - j)
                {
                    stack[sp++] = new StackItem { p = j + 1, r = r };
                    r = i - 1;
                }
                else
                {
                    stack[sp++] = new StackItem { p = p, r = i - 1 };
                    p = j + 1;
                }
            }
            for (i = p + 1; i <= r; ++i)
            {
                piv = _keys[i];
                for (j = i; j > p && !Geom.VertLeq(in st[piv], in st[_keys[j - 1]]); --j)
                {
                    _keys[j] = _keys[j - 1];
                }
                _keys[j] = piv;
            }
        }

#if DEBUG
        p = 0;
        r = _size - 1;
        for (i = p; i < r; ++i)
        {
            Debug.Assert(Geom.VertLeq(in st[_keys[i + 1]], in st[_keys[i]]), "Wrong sort");
        }
#endif

        for (i = 0; i < _size; ++i)
        {
            _mesh.V(_keys[i])._pqHandle = -(i + 1);
        }

        _max = _size;
        _initialized = true;
        _heap.Init();
    }

    /// <summary>Adds an input vertex; Init assigns its handle after sorting.</summary>
    public void AddInitial(int value)
    {
        Debug.Assert(!_initialized);

        // Grow only when the array is actually full, so a queue sized to its
        // input never resizes at all.
        int curr = _size;
        if (curr == _max)
        {
            _max = Mesh.GrownSize(_max, checked(curr + 1), 8);
            Array.Resize(ref _keys, _max);
        }

        _keys[curr] = value;
        _size = curr + 1;
    }

    /// <summary>Adds an intersection vertex discovered after Init.</summary>
    public int Insert(int value)
    {
        Debug.Assert(_initialized);
        return _heap.Insert(value);
    }

    public int ExtractMin()
    {
        Debug.Assert(_initialized);

        if (_size == 0)
        {
            return _heap.ExtractMin();
        }
        int sortMin = _keys[_size - 1];
        if (!_heap.Empty)
        {
            int heapMin = _heap.Minimum();
            if (Geom.VertLeq(in _mesh._st[heapMin], in _mesh._st[sortMin]))
                return _heap.ExtractMin();
        }
        do {
            --_size;
        } while (_size > 0 && _keys[_size - 1] == Mesh.Nil);

        return sortMin;
    }

    public int Minimum()
    {
        Debug.Assert(_initialized);

        if (_size == 0)
        {
            return _heap.Minimum();
        }
        int sortMin = _keys[_size - 1];
        if (!_heap.Empty)
        {
            int heapMin = _heap.Minimum();
            if (Geom.VertLeq(in _mesh._st[heapMin], in _mesh._st[sortMin]))
                return heapMin;
        }
        return sortMin;
    }

    public void Remove(int handle)
    {
        Debug.Assert(_initialized);

        int curr = handle;
        if (curr >= 0)
        {
            _heap.Remove(handle);
            return;
        }
        curr = -(curr + 1);
        Debug.Assert(curr < _max && _keys[curr] != Mesh.Nil);

        _keys[curr] = Mesh.Nil;
        while (_size > 0 && _keys[_size - 1] == Mesh.Nil)
        {
            --_size;
        }
    }
}
