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
/// </summary>
internal sealed class Dict
{
    private struct NodeRec
    {
        internal int _key;
        internal int _prev, _next;
    }

    private NodeRec[] _nodes = new NodeRec[64];
    private int _count;
    private int _free = Mesh.Nil;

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
        return n;
    }

    private void FreeNode(int n)
    {
        _nodes[n]._next = _free;
        _free = n;
    }

    public void Init()
    {
        _head = NewNode();
        _nodes[_head]._key = Mesh.Nil;
        _nodes[_head]._prev = _head;
        _nodes[_head]._next = _head;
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
        do {
            node = _nodes[node]._prev;
        } while (_nodes[node]._key != Mesh.Nil && !_tess.EdgeLeq(_nodes[node]._key, key));

        int newNode = NewNode();
        _nodes[newNode]._key = key;
        _nodes[newNode]._next = _nodes[node]._next;
        _nodes[_nodes[node]._next]._prev = newNode;
        _nodes[newNode]._prev = node;
        _nodes[node]._next = newNode;

        return newNode;
    }

    public int Find(int key)
    {
        int node = _head;
        _tess.PrepareEdgeLeqFixed(key);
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
        _nodes[_nodes[node]._next]._prev = _nodes[node]._prev;
        _nodes[_nodes[node]._prev]._next = _nodes[node]._next;
        FreeNode(node);
    }
}
