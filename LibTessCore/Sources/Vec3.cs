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

public struct Vec3
{
    public readonly static Vec3 Zero = new Vec3();

    public Real X, Y, Z;

    public Real this[int index]
    {
        readonly get => index switch
        {
            0 => X,
            1 => Y,
            2 => Z,
            _ => throw new IndexOutOfRangeException()
        };
        set
        {
            if (index == 0) X = value;
            else if (index == 1) Y = value;
            else if (index == 2) Z = value;
            else throw new IndexOutOfRangeException();
        }
    }

    public Vec3(Real x, Real y, Real z)
    {
        X = x;
        Y = y;
        Z = z;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Sub(ref Vec3 lhs, ref Vec3 rhs, out Vec3 result)
    {
        result.X = lhs.X - rhs.X;
        result.Y = lhs.Y - rhs.Y;
        result.Z = lhs.Z - rhs.Z;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Neg(ref Vec3 v)
    {
        v.X = -v.X;
        v.Y = -v.Y;
        v.Z = -v.Z;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static void Dot(ref Vec3 u, ref Vec3 v, out Real dot)
    {
        dot = u.X * v.X + u.Y * v.Y + u.Z * v.Z;
    }

    /// <summary>
    /// Normalizes the vector in place. A zero-length (or non-finite) vector
    /// has no direction to keep, so instead of silently filling the caller's
    /// data with NaN this throws.
    /// </summary>
    /// <exception cref="InvalidOperationException">The vector's length is zero or not finite.</exception>
    public static void Normalize(ref Vec3 v)
    {
        var len = v.X * v.X + v.Y * v.Y + v.Z * v.Z;
        if (!(len > 0.0f) || Real.IsInfinity(len))
        {
            throw new InvalidOperationException("Cannot normalize a vector with zero or non-finite length.");
        }
        len = 1.0f / (Real)Math.Sqrt(len);
        v.X *= len;
        v.Y *= len;
        v.Z *= len;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static int LongAxis(ref Vec3 v)
    {
        int i = 0;
        if (Math.Abs(v.Y) > Math.Abs(v.X)) i = 1;
        if (Math.Abs(v.Z) > Math.Abs(i == 0 ? v.X : v.Y)) i = 2;
        return i;
    }

    public override readonly string ToString() => $"{X}, {Y}, {Z}";
}
