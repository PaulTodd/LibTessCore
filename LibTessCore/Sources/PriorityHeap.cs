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
/// Binary heap of vertex indices keyed by <see cref="Geom.VertLeq"/> over the
/// mesh arena, with stable handles so arbitrary vertices can be removed
/// (needed when the sweep merges vertices). <see cref="Mesh.Nil"/> marks an
/// empty key slot.
/// </summary>
internal sealed class PriorityHeap
{
    public const int InvalidHandle = 0x0fffffff;

    private struct HandleElem
    {
        internal int _key;
        internal int _node;
    }

    private readonly Mesh _mesh;
    private int[] _nodes;
    private HandleElem[] _handles;
    private int _size, _max;
    private int _freeList;
    private bool _initialized;

    public bool Empty => _size == 0;

    public PriorityHeap(Mesh mesh, int initialSize)
    {
        _mesh = mesh;

        _nodes = new int[initialSize + 1];
        _handles = new HandleElem[initialSize + 1];

        _size = 0;
        _max = initialSize;
        _freeList = 0;
        _initialized = false;

        _nodes[1] = 1;
        _handles[1]._key = Mesh.Nil;
    }

    /// <summary>
    /// Returns the heap to its just-constructed state, keeping the arrays for
    /// reuse. Every key was already reset by ExtractMin/Remove when the
    /// previous sweep drained the queue, so this is O(1).
    /// </summary>
    public void Reset()
    {
        Debug.Assert(_size == 0);
        _freeList = 0;
        _initialized = false;
        _nodes[1] = 1;
        _handles[1]._key = Mesh.Nil;
    }

    private void FloatDown(int curr)
    {
        var st = _mesh._st;
        int child;
        int hCurr, hChild;

        hCurr = _nodes[curr];
        while (true)
        {
            // The child existence check comes first, so _nodes is never read
            // past _size and the arrays only need _max+1 slots. (The original
            // read _nodes[child] before checking, which forced the heap to
            // keep twice the required capacity just to make that read legal.)
            child = curr << 1;
            if (child > _size)
            {
                _nodes[curr] = hCurr;
                _handles[hCurr]._node = curr;
                break;
            }
            if (child < _size && Geom.VertLeq(in st[_handles[_nodes[child + 1]]._key], in st[_handles[_nodes[child]]._key]))
            {
                ++child;
            }

            Debug.Assert(child <= _max);

            hChild = _nodes[child];
            if (Geom.VertLeq(in st[_handles[hCurr]._key], in st[_handles[hChild]._key]))
            {
                _nodes[curr] = hCurr;
                _handles[hCurr]._node = curr;
                break;
            }

            _nodes[curr] = hChild;
            _handles[hChild]._node = curr;
            curr = child;
        }
    }

    private void FloatUp(int curr)
    {
        var st = _mesh._st;
        int parent;
        int hCurr, hParent;

        hCurr = _nodes[curr];
        while (true)
        {
            parent = curr >> 1;
            hParent = _nodes[parent];
            if (parent == 0 || Geom.VertLeq(in st[_handles[hParent]._key], in st[_handles[hCurr]._key]))
            {
                _nodes[curr] = hCurr;
                _handles[hCurr]._node = curr;
                break;
            }
            _nodes[curr] = hParent;
            _handles[hParent]._node = curr;
            curr = parent;
        }
    }

    public void Init()
    {
        for (int i = _size; i >= 1; --i)
        {
            FloatDown(i);
        }
        _initialized = true;
    }

    public int Insert(int value)
    {
        int curr = ++_size;
        if (curr > _max)
        {
            _max = checked(_max * 2);
            Array.Resize(ref _nodes, _max + 1);
            Array.Resize(ref _handles, _max + 1);
        }

        int free;
        if (_freeList == 0)
        {
            free = curr;
        }
        else
        {
            free = _freeList;
            _freeList = _handles[free]._node;
        }

        _nodes[curr] = free;
        _handles[free]._node = curr;
        _handles[free]._key = value;

        if (_initialized)
        {
            FloatUp(curr);
        }

        Debug.Assert(free != InvalidHandle);
        return free;
    }

    public int ExtractMin()
    {
        Debug.Assert(_initialized);

        int hMin = _nodes[1];
        int min = _handles[hMin]._key;

        if (_size > 0)
        {
            _nodes[1] = _nodes[_size];
            _handles[_nodes[1]]._node = 1;

            _handles[hMin]._key = Mesh.Nil;
            _handles[hMin]._node = _freeList;
            _freeList = hMin;

            if (--_size > 0)
            {
                FloatDown(1);
            }
        }

        return min;
    }

    public int Minimum()
    {
        Debug.Assert(_initialized);
        return _handles[_nodes[1]]._key;
    }

    public void Remove(int handle)
    {
        Debug.Assert(_initialized);

        int hCurr = handle;
        Debug.Assert(hCurr >= 1 && hCurr <= _max && _handles[hCurr]._key != Mesh.Nil);

        int curr = _handles[hCurr]._node;
        _nodes[curr] = _nodes[_size];
        _handles[_nodes[curr]]._node = curr;

        if (curr <= --_size)
        {
            var st = _mesh._st;
            if (curr <= 1 || Geom.VertLeq(in st[_handles[_nodes[curr >> 1]]._key], in st[_handles[_nodes[curr]]._key]))
            {
                FloatDown(curr);
            }
            else
            {
                FloatUp(curr);
            }
        }

        _handles[hCurr]._key = Mesh.Nil;
        _handles[hCurr]._node = _freeList;
        _freeList = hCurr;
    }
}
