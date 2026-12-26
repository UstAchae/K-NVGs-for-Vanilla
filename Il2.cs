using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;

namespace KNvgsVanilla;

// Small helpers for the game's IL2CPP objects as BepInEx 6 shows them.
internal static class Il2
{
    // The same game object: the wrapper around it may be another one each time it is read, so ReferenceEquals tells
    // nothing here. Two nulls are not the same object.
    internal static bool Same(Il2CppObjectBase? a, Il2CppObjectBase? b) =>
        a is not null && b is not null && a.Pointer == b.Pointer;

    // A game array or sequence copied once into a managed array, so that going over it every frame makes nothing new.
    internal static Renderer[] Copy(Il2CppReferenceArray<Renderer>? from)
    {
        if (from == null)
            return Array.Empty<Renderer>();
        Renderer[] to = new Renderer[from.Length];
        for (int i = 0; i < to.Length; i++)
            to[i] = from[i];
        return to;
    }

    internal static Material[] CopyMaterials(Il2CppReferenceArray<Material> from)
    {
        Material[] to = new Material[from.Length];
        for (int i = 0; i < to.Length; i++)
            to[i] = from[i];
        return to;
    }

    private static readonly HashSet<string> Said = new();

    // For a line reached every frame: its text is put together the first time alone.
    internal static bool First(ref bool said)
    {
        if (said)
            return false;
        return said = true;
    }

    // Logged once, by its own text.
    internal static void Once(string text)
    {
        if (Said.Add(text))
            Plugin.Log?.LogInfo(text);
    }
}
