using System;
using System.Reflection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace UstAchae.Fast;

// BepInEx's way into the game leaves a small object in the game's memory for every number, place or matrix asked for, even for
// two vectors added. Hundreds of kilobytes a frame, which the game then stops to clear away. Weave.cs, run on the built DLL,
// puts these in the place of such calls, so the code itself is written as ever:
//  - the plain arithmetic is done here, as Unity's own code does it (compared with the game's own machine code, bit for bit);
//  - the rest calls the very same game function, straight at its address (made by Weave.cs, one for each function). An object
//    that is null or destroyed goes the old way, whose exception is an ordinary one.
// A method here stands for Type::Method by its name, Type_Method, and its parameters; an object's own comes first.
internal static unsafe class Fast
{
    private static readonly int Cached = OffsetOfNative();

    private static int OffsetOfNative() => (int)typeof(Object).GetField("NativeFieldOffset_m_CachedPtr", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    // ---- for the calls Weave.cs makes ----
    internal static nint InfoOf(Type type, string field)
    {
        try { return (nint)(IntPtr)(type.GetField(field, BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null) ?? IntPtr.Zero); }
        catch (Exception) { return 0; }
    }

    // 0: not to be called so.
    internal static nint CodeOf(nint info)
    {
        if (info == 0)
            return 0;
        nint code = UnityVersionHandler.Wrap((Il2CppMethodInfo*)info).MethodPointer;
        return code == *(nint*)info ? code : 0;
    }

    // An object the game function can be given; 0: null or destroyed.
    internal static nint Living(Il2CppObjectBase? unity)
    {
        if (unity is null)
            return 0;
        nint at = unity.Pointer;
        return at != 0 && *(nint*)(at + Cached) != 0 ? at : 0;
    }

    internal static nint VirtualInfo(nint self, nint info) => Il2CppInterop.Runtime.IL2CPP.il2cpp_object_get_virtual_method(self, info);
    internal static nint VirtualCode(nint info) => *(nint*)info;

    // ---- objects ----
    internal static bool Object_op_Equality(Object? a, Object? b)
    {
        nint left = a is null ? 0 : a.Pointer, right = b is null ? 0 : b.Pointer;
        if (left == right)
            return true;
        if (right == 0)
            return *(nint*)(left + Cached) == 0;
        return left == 0 && *(nint*)(right + Cached) == 0;
    }

    internal static bool Object_op_Inequality(Object? a, Object? b) => !Object_op_Equality(a, b);
    internal static bool Object_op_Implicit(Object? a) => Living(a) != 0;

    // ---- one number ----
    internal static float Mathf_Max(float a, float b) => a > b ? a : b;
    internal static float Mathf_Min(float a, float b) => a < b ? a : b;
    internal static int Mathf_Max(int a, int b) => a > b ? a : b;
    internal static int Mathf_Min(int a, int b) => a < b ? a : b;
    internal static float Mathf_Abs(float a) => MathF.Abs(a);
    internal static float Mathf_Sign(float a) => a >= 0f ? 1f : -1f;
    internal static float Mathf_Clamp(float a, float min, float max) => a < min ? min : a > max ? max : a;
    internal static int Mathf_Clamp(int a, int min, int max) => a < min ? min : a > max ? max : a;
    internal static float Mathf_Clamp01(float a) => a < 0f ? 0f : a > 1f ? 1f : a;
    internal static float Mathf_Lerp(float a, float b, float t) => a + (b - a) * Mathf_Clamp01(t);
    internal static float Mathf_InverseLerp(float a, float b, float at) => a != b ? Mathf_Clamp01((at - a) / (b - a)) : 0f;
    internal static float Mathf_MoveTowards(float a, float b, float most) => MathF.Abs(b - a) <= most ? b : a + Mathf_Sign(b - a) * most;
    internal static float Mathf_SmoothStep(float a, float b, float t)
    {
        t = Mathf_Clamp01(t);
        t = -2f * t * t * t + 3f * t * t;
        return b * t + a * (1f - t);
    }
    internal static float Mathf_Sqrt(float a) => (float)Math.Sqrt(a);
    internal static float Mathf_Exp(float a) => (float)Math.Exp(a);
    internal static float Mathf_Log(float a) => (float)Math.Log(a);
    internal static float Mathf_Sin(float a) => (float)Math.Sin(a);
    internal static float Mathf_Cos(float a) => (float)Math.Cos(a);
    internal static float Mathf_Tan(float a) => (float)Math.Tan(a);
    internal static float Mathf_Asin(float a) => (float)Math.Asin(a);
    internal static float Mathf_Acos(float a) => (float)Math.Acos(a);
    internal static float Mathf_Atan(float a) => (float)Math.Atan(a);
    internal static float Mathf_Atan2(float a, float b) => (float)Math.Atan2(a, b);
    internal static float Mathf_Floor(float a) => (float)Math.Floor(a);
    internal static float Mathf_Ceil(float a) => (float)Math.Ceiling(a);
    internal static float Mathf_Round(float a) => (float)Math.Round(a);
    internal static int Mathf_RoundToInt(float a) => (int)Math.Round(a);
    internal static int Mathf_FloorToInt(float a) => (int)Math.Floor(a);
    internal static int Mathf_CeilToInt(float a) => (int)Math.Ceiling(a);

    // ---- two ----
    private static Vector2 V(float x, float y) { Vector2 v = default; v.x = x; v.y = y; return v; }
    internal static Vector2 Vector2_ctor(float x, float y) => V(x, y);
    internal static void Vector2_ctor(ref Vector2 v, float x, float y) { v.x = x; v.y = y; }
    internal static Vector2 Vector2_get_zero() => default;
    internal static Vector2 Vector2_get_one() => V(1f, 1f);
    internal static Vector2 Vector2_op_Addition(Vector2 a, Vector2 b) => V(a.x + b.x, a.y + b.y);
    internal static Vector2 Vector2_op_Subtraction(Vector2 a, Vector2 b) => V(a.x - b.x, a.y - b.y);
    internal static Vector2 Vector2_op_UnaryNegation(Vector2 a) => V(-a.x, -a.y);
    internal static Vector2 Vector2_op_Multiply(Vector2 a, float d) => V(a.x * d, a.y * d);
    internal static Vector2 Vector2_op_Multiply(float d, Vector2 a) => V(a.x * d, a.y * d);
    internal static Vector2 Vector2_op_Division(Vector2 a, float d) => V(a.x / d, a.y / d);
    internal static float Vector2_get_sqrMagnitude(ref Vector2 a) => a.x * a.x + a.y * a.y;
    internal static float Vector2_get_magnitude(ref Vector2 a) => MathF.Sqrt(a.x * a.x + a.y * a.y);
    internal static Vector2 Vector2_Lerp(Vector2 a, Vector2 b, float t) { t = Mathf_Clamp01(t); return V(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t); }
    internal static Vector2 Vector2_op_Implicit(Vector3 a) => V(a.x, a.y);
    internal static Vector3 Vector2_op_Implicit(Vector2 a) => V(a.x, a.y, 0f);

    // ---- three ----
    private static Vector3 V(float x, float y, float z) { Vector3 v = default; v.x = x; v.y = y; v.z = z; return v; }
    internal static Vector3 Vector3_ctor(float x, float y, float z) => V(x, y, z);
    internal static void Vector3_ctor(ref Vector3 v, float x, float y, float z) { v.x = x; v.y = y; v.z = z; }
    internal static Vector3 Vector3_get_zero() => default;
    internal static Vector3 Vector3_get_one() => V(1f, 1f, 1f);
    internal static Vector3 Vector3_get_up() => V(0f, 1f, 0f);
    internal static Vector3 Vector3_get_down() => V(0f, -1f, 0f);
    internal static Vector3 Vector3_get_right() => V(1f, 0f, 0f);
    internal static Vector3 Vector3_get_left() => V(-1f, 0f, 0f);
    internal static Vector3 Vector3_get_forward() => V(0f, 0f, 1f);
    internal static Vector3 Vector3_get_back() => V(0f, 0f, -1f);
    internal static Vector3 Vector3_op_Addition(Vector3 a, Vector3 b) => V(a.x + b.x, a.y + b.y, a.z + b.z);
    internal static Vector3 Vector3_op_Subtraction(Vector3 a, Vector3 b) => V(a.x - b.x, a.y - b.y, a.z - b.z);
    internal static Vector3 Vector3_op_UnaryNegation(Vector3 a) => V(-a.x, -a.y, -a.z);
    internal static Vector3 Vector3_op_Multiply(Vector3 a, float d) => V(a.x * d, a.y * d, a.z * d);
    internal static Vector3 Vector3_op_Multiply(float d, Vector3 a) => V(a.x * d, a.y * d, a.z * d);
    internal static Vector3 Vector3_op_Division(Vector3 a, float d) => V(a.x / d, a.y / d, a.z / d);
    internal static bool Vector3_op_Equality(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
        return x * x + y * y + z * z < 9.99999944E-11f;
    }
    internal static bool Vector3_op_Inequality(Vector3 a, Vector3 b) => !Vector3_op_Equality(a, b);
    internal static Vector3 Vector3_Scale(Vector3 a, Vector3 b) => V(a.x * b.x, a.y * b.y, a.z * b.z);
    internal static Vector3 Vector3_Cross(Vector3 a, Vector3 b) => V(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
    internal static float Vector3_Dot(Vector3 a, Vector3 b) => a.x * b.x + a.y * b.y + a.z * b.z;
    internal static float Vector3_get_sqrMagnitude(ref Vector3 a) => a.x * a.x + a.y * a.y + a.z * a.z;
    internal static float Vector3_get_magnitude(ref Vector3 a) => MathF.Sqrt(a.x * a.x + a.y * a.y + a.z * a.z);
    internal static float Vector3_Distance(Vector3 a, Vector3 b)
    {
        float x = a.x - b.x, y = a.y - b.y, z = a.z - b.z;
        return MathF.Sqrt(x * x + y * y + z * z);
    }
    internal static Vector3 Vector3_get_normalized(ref Vector3 a)
    {
        float length = Vector3_get_magnitude(ref a);
        return length > 1E-05f ? V(a.x / length, a.y / length, a.z / length) : default;
    }
    internal static Vector3 Vector3_Lerp(Vector3 a, Vector3 b, float t)
    {
        t = Mathf_Clamp01(t);
        return V(a.x + (b.x - a.x) * t, a.y + (b.y - a.y) * t, a.z + (b.z - a.z) * t);
    }

    // ---- four ----
    private static Vector4 V(float x, float y, float z, float w) { Vector4 v = default; v.x = x; v.y = y; v.z = z; v.w = w; return v; }
    internal static Vector4 Vector4_ctor(float x, float y, float z, float w) => V(x, y, z, w);
    internal static void Vector4_ctor(ref Vector4 v, float x, float y, float z, float w) { v.x = x; v.y = y; v.z = z; v.w = w; }
    internal static Vector4 Vector4_get_zero() => default;
    internal static Vector4 Vector4_get_one() => V(1f, 1f, 1f, 1f);
    internal static Vector4 Vector4_op_Implicit(Vector3 a) => V(a.x, a.y, a.z, 0f);
    internal static Vector3 Vector4_op_Implicit(Vector4 a) => V(a.x, a.y, a.z);
    internal static Vector2 Vector4_op_Implicit_Vector2(Vector4 a) => V(a.x, a.y);
    internal static Vector4 Vector4_op_Addition(Vector4 a, Vector4 b) => V(a.x + b.x, a.y + b.y, a.z + b.z, a.w + b.w);
    internal static Vector4 Vector4_op_Subtraction(Vector4 a, Vector4 b) => V(a.x - b.x, a.y - b.y, a.z - b.z, a.w - b.w);
    internal static Vector4 Vector4_op_Multiply(Vector4 a, float d) => V(a.x * d, a.y * d, a.z * d, a.w * d);

    internal static int Vector2Int_get_x(ref Vector2Int a) => a.m_X;
    internal static int Vector2Int_get_y(ref Vector2Int a) => a.m_Y;
    private static Color C(float r, float g, float b, float a) { Color c = default; c.r = r; c.g = g; c.b = b; c.a = a; return c; }
    internal static Color Color_ctor(float r, float g, float b, float a) => C(r, g, b, a);
    internal static void Color_ctor(ref Color c, float r, float g, float b, float a) => c = C(r, g, b, a);
    internal static Color Color_get_clear() => default;
    internal static Color Color_get_white() => C(1f, 1f, 1f, 1f);
    internal static Color Color_get_black() => C(0f, 0f, 0f, 1f);
    internal static Vector3 Bounds_get_center(ref Bounds b) => b.m_Center;
    internal static Vector3 Bounds_get_extents(ref Bounds b) => b.m_Extents;
    internal static Vector3 Bounds_get_size(ref Bounds b) => V(b.m_Extents.x * 2f, b.m_Extents.y * 2f, b.m_Extents.z * 2f);
    internal static Vector3 Bounds_get_min(ref Bounds b) => V(b.m_Center.x - b.m_Extents.x, b.m_Center.y - b.m_Extents.y, b.m_Center.z - b.m_Extents.z);
    internal static Vector3 Bounds_get_max(ref Bounds b) => V(b.m_Center.x + b.m_Extents.x, b.m_Center.y + b.m_Extents.y, b.m_Center.z + b.m_Extents.z);
    internal static int RenderTextureDescriptor_get_width(ref RenderTextureDescriptor d) => d._width_k__BackingField;
    internal static int RenderTextureDescriptor_get_height(ref RenderTextureDescriptor d) => d._height_k__BackingField;

    // ---- turns ----
    private static Quaternion Q(float x, float y, float z, float w) { Quaternion q = default; q.x = x; q.y = y; q.z = z; q.w = w; return q; }
    internal static Quaternion Quaternion_ctor(float x, float y, float z, float w) => Q(x, y, z, w);
    internal static void Quaternion_ctor(ref Quaternion q, float x, float y, float z, float w) => q = Q(x, y, z, w);
    internal static Quaternion Quaternion_get_identity() => Q(0f, 0f, 0f, 1f);
    internal static float Quaternion_Dot(Quaternion a, Quaternion b) => a.x * b.x + a.y * b.y + a.z * b.z + a.w * b.w;
    internal static Quaternion Quaternion_op_Multiply(Quaternion a, Quaternion b) => Q(
        a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
        a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z,
        a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x,
        a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z);
    internal static Vector3 Quaternion_op_Multiply(Quaternion q, Vector3 p)
    {
        float x = q.x * 2f, y = q.y * 2f, z = q.z * 2f;
        float xx = q.x * x, yy = q.y * y, zz = q.z * z, xy = q.x * y, xz = q.x * z, yz = q.y * z, wx = q.w * x, wy = q.w * y, wz = q.w * z;
        return V((1f - (yy + zz)) * p.x + (xy - wz) * p.y + (xz + wy) * p.z,
            (xy + wz) * p.x + (1f - (xx + zz)) * p.y + (yz - wx) * p.z,
            (xz - wy) * p.x + (yz + wx) * p.y + (1f - (xx + yy)) * p.z);
    }

    internal static Quaternion Quaternion_get_normalized(ref Quaternion q)
    {
        float length = MathF.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
        return length < float.Epsilon ? Quaternion_get_identity() : Q(q.x / length, q.y / length, q.z / length, q.w / length);
    }

    // ---- matrices ----
    internal static Matrix4x4 Matrix4x4_get_identity() { Matrix4x4 m = default; m.m00 = m.m11 = m.m22 = m.m33 = 1f; return m; }
    internal static Matrix4x4 Matrix4x4_Translate(Vector3 v)
    {
        Matrix4x4 m = Matrix4x4_get_identity();
        m.m03 = v.x; m.m13 = v.y; m.m23 = v.z;
        return m;
    }
    internal static Matrix4x4 Matrix4x4_op_Multiply(Matrix4x4 a, Matrix4x4 b)
    {
        Matrix4x4 m = default;
        m.m00 = a.m00 * b.m00 + a.m01 * b.m10 + a.m02 * b.m20 + a.m03 * b.m30;
        m.m01 = a.m00 * b.m01 + a.m01 * b.m11 + a.m02 * b.m21 + a.m03 * b.m31;
        m.m02 = a.m00 * b.m02 + a.m01 * b.m12 + a.m02 * b.m22 + a.m03 * b.m32;
        m.m03 = a.m00 * b.m03 + a.m01 * b.m13 + a.m02 * b.m23 + a.m03 * b.m33;
        m.m10 = a.m10 * b.m00 + a.m11 * b.m10 + a.m12 * b.m20 + a.m13 * b.m30;
        m.m11 = a.m10 * b.m01 + a.m11 * b.m11 + a.m12 * b.m21 + a.m13 * b.m31;
        m.m12 = a.m10 * b.m02 + a.m11 * b.m12 + a.m12 * b.m22 + a.m13 * b.m32;
        m.m13 = a.m10 * b.m03 + a.m11 * b.m13 + a.m12 * b.m23 + a.m13 * b.m33;
        m.m20 = a.m20 * b.m00 + a.m21 * b.m10 + a.m22 * b.m20 + a.m23 * b.m30;
        m.m21 = a.m20 * b.m01 + a.m21 * b.m11 + a.m22 * b.m21 + a.m23 * b.m31;
        m.m22 = a.m20 * b.m02 + a.m21 * b.m12 + a.m22 * b.m22 + a.m23 * b.m32;
        m.m23 = a.m20 * b.m03 + a.m21 * b.m13 + a.m22 * b.m23 + a.m23 * b.m33;
        m.m30 = a.m30 * b.m00 + a.m31 * b.m10 + a.m32 * b.m20 + a.m33 * b.m30;
        m.m31 = a.m30 * b.m01 + a.m31 * b.m11 + a.m32 * b.m21 + a.m33 * b.m31;
        m.m32 = a.m30 * b.m02 + a.m31 * b.m12 + a.m32 * b.m22 + a.m33 * b.m32;
        m.m33 = a.m30 * b.m03 + a.m31 * b.m13 + a.m32 * b.m23 + a.m33 * b.m33;
        return m;
    }
    internal static Vector4 Matrix4x4_op_Multiply(Matrix4x4 m, Vector4 v) => V(
        m.m00 * v.x + m.m01 * v.y + m.m02 * v.z + m.m03 * v.w,
        m.m10 * v.x + m.m11 * v.y + m.m12 * v.z + m.m13 * v.w,
        m.m20 * v.x + m.m21 * v.y + m.m22 * v.z + m.m23 * v.w,
        m.m30 * v.x + m.m31 * v.y + m.m32 * v.z + m.m33 * v.w);
    internal static Vector4 Matrix4x4_GetColumn(ref Matrix4x4 m, int column) => column switch
    {
        0 => V(m.m00, m.m10, m.m20, m.m30),
        1 => V(m.m01, m.m11, m.m21, m.m31),
        2 => V(m.m02, m.m12, m.m22, m.m32),
        3 => V(m.m03, m.m13, m.m23, m.m33),
        _ => throw new IndexOutOfRangeException("Invalid column index!"),
    };
    internal static Vector3 Matrix4x4_MultiplyPoint3x4(ref Matrix4x4 m, Vector3 p) => V(
        m.m00 * p.x + m.m01 * p.y + m.m02 * p.z + m.m03,
        m.m10 * p.x + m.m11 * p.y + m.m12 * p.z + m.m13,
        m.m20 * p.x + m.m21 * p.y + m.m22 * p.z + m.m23);
    internal static Vector3 Matrix4x4_MultiplyVector(ref Matrix4x4 m, Vector3 p) => V(
        m.m00 * p.x + m.m01 * p.y + m.m02 * p.z,
        m.m10 * p.x + m.m11 * p.y + m.m12 * p.z,
        m.m20 * p.x + m.m21 * p.y + m.m22 * p.z);
    internal static Matrix4x4 Matrix4x4_get_inverse(ref Matrix4x4 m) => Matrix4x4.Inverse(m);
}
