using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;

// This mod's own code compiled while the game loads, on a thread of its own, not a piece at a time in the middle of a
// raid: the first aim with the bare eye took 29 ms, 11 to 19 of them its code being compiled. Nothing is run: a method
// compiled ahead waits for its first call. Begun some frames after the first, when every plugin's patches are in; a method
// that Harmony has patched is left alone.
internal static class Early
{
    private const int From = 60;      // frames
    private static int _frame;
    private static string? _done;

    // Called every frame, on the game's own thread. `and`: assemblies of this mod's beside this one.
    internal static void Update(Action<string> say, Func<Assembly, bool>? and = null)
    {
        if (_frame <= From)
        {
            if (_frame++ != From)
                return;
            var of = new List<Assembly> { typeof(Early).Assembly };
            if (and != null)
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                    if (and(assembly))
                        of.Add(assembly);
            Start(of);
        }
        else if (_done != null)
        {
            say(_done);
            _done = null;
        }
    }

    private static void Start(List<Assembly> of)
    {
        var patched = new HashSet<RuntimeMethodHandle>();
        try
        {
            foreach (MethodBase method in HarmonyLib.Harmony.GetAllPatchedMethods())
            {
                try { patched.Add(method.MethodHandle); }
                catch (Exception) { }   // (one without a handle is not ours)
            }
        }
        catch (Exception)
        {
            return;
        }
        new Thread(() => Run(of, patched)) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Compiled ahead" }.Start();
    }

    private static void Compile(MethodBase method, HashSet<RuntimeMethodHandle> patched, ref int count, ref int left)
    {
        // (A static constructor runs once, when its type is first used: compiled then.)
        if (method.IsAbstract || method.ContainsGenericParameters || method.DeclaringType is not { ContainsGenericParameters: false } || method is ConstructorInfo { IsStatic: true })
            return;
        try
        {
            if (patched.Contains(method.MethodHandle) || method.GetMethodBody() == null)
                return;
            RuntimeHelpers.PrepareMethod(method.MethodHandle);
            count++;
        }
        catch (Exception)
        {
            left++;   // compiled when it is first called, as before
        }
    }

    private static void Run(List<Assembly> of, HashSet<RuntimeMethodHandle> patched)
    {
        long began = Stopwatch.GetTimestamp();
        int count = 0, left = 0;
        try
        {
            foreach (Assembly assembly in of)
            {
                foreach (Type type in assembly.GetTypes())
                {
                    if (type.ContainsGenericParameters)
                        continue;
                    foreach (MemberInfo member in type.GetMembers(BindingFlags.DeclaredOnly | BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (member is MethodBase method)
                            Compile(method, patched, ref count, ref left);
                    }
                }
                Module module = assembly.ManifestModule;
                for (int token = 0x0A000001; ; token++)   // what it calls of others' (the game's, by way of the interop assemblies)
                {
                    MemberInfo? member;
                    try { member = module.ResolveMember(token); }
                    catch (ArgumentOutOfRangeException) { break; }
                    catch (Exception) { continue; }       // (one of a generic type: only in its own place can it be told)
                    if (member is MethodBase method)
                        Compile(method, patched, ref count, ref left);
                }
            }
            _done = $"Compiled ahead: {count} methods in {Stopwatch.GetElapsedTime(began).TotalSeconds:0.0} s, {left} left for their first call.";
        }
        catch (Exception e)
        {
            _done = $"Compiled ahead: {count} methods, then stopped ({e.GetType().Name}: {e.Message}).";
        }
    }
}
