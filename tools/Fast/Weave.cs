using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

// Weave.exe <dll> <folder of references>...: see Fast.cs. Changes the DLL in place; one already changed is left as it is.
// Only what is listed is called straight at its address: functions that answer with a plain value and, given objects that are
// alive, throw nothing (an exception of the game's own must not run through such a call).
var listed = new Dictionary<string, string[]>
{
    ["Transform"] = new[] { "get_position", "get_rotation", "get_localRotation", "get_localPosition", "get_forward", "get_up", "get_right", "get_lossyScale", "get_localScale", "get_childCount",
        "get_localToWorldMatrix", "get_worldToLocalMatrix", "TransformPoint", "TransformVector", "TransformDirection", "InverseTransformPoint", "InverseTransformVector", "InverseTransformDirection", "IsChildOf" },
    ["Time"] = new[] { "get_frameCount", "get_time", "get_deltaTime", "get_unscaledTime", "get_unscaledDeltaTime", "get_timeScale", "get_realtimeSinceStartup" },
    ["Texture"] = new[] { "get_width", "get_height" },
    ["RenderTexture"] = new[] { "get_format", "get_graphicsFormat", "IsCreated" },
    ["Camera"] = new[] { "get_nonJitteredProjectionMatrix", "get_projectionMatrix", "get_worldToCameraMatrix", "get_pixelWidth", "get_pixelHeight", "get_fieldOfView", "get_nearClipPlane", "get_farClipPlane",
        "get_aspect", "get_depthTextureMode", "get_cullingMask", "get_actualRenderingPath" },
    ["Renderer"] = new[] { "get_enabled", "get_bounds", "get_localToWorldMatrix", "get_shadowCastingMode", "get_forceRenderingOff", "get_isVisible" },
    ["SkinnedMeshRenderer"] = new[] { "get_updateWhenOffscreen" },
    ["Behaviour"] = new[] { "get_enabled", "get_isActiveAndEnabled" },
    ["GameObject"] = new[] { "get_activeInHierarchy", "get_activeSelf", "get_layer" },
    ["Light"] = new[] { "get_shadows", "get_range", "get_spotAngle", "get_intensity", "get_type", "get_color" },
    ["Mesh"] = new[] { "get_subMeshCount", "get_bounds", "get_vertexCount" },
    ["Material"] = new[] { "HasProperty(Int32)", "GetFloat(Int32)", "GetVector(Int32)", "GetColor(Int32)", "get_renderQueue", "get_passCount" },
    ["Input"] = new[] { "GetKey(KeyCode)", "GetKeyDown(KeyCode)" },
    ["Quaternion"] = new[] { "Inverse", "Slerp", "SlerpUnclamped", "Lerp", "AngleAxis", "Euler", "LookRotation", "Angle", "op_Equality", "FromToRotation" },
    ["Matrix4x4"] = new[] { "Inverse", "TRS" },
    ["Vector3"] = new[] { "Angle", "ProjectOnPlane", "SignedAngle" },
    ["Mathf"] = new[] { "Approximately", "DeltaAngle", "Repeat" },
    ["Color"] = new[] { "op_Multiply" },
    ["RenderTargetIdentifier"] = new[] { "op_Implicit" },
};

string path = Path.GetFullPath(args[0]);
var resolver = new DefaultAssemblyResolver();
foreach (string folder in args.Skip(1))
    resolver.AddSearchDirectory(folder);
using var module = ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(path)), new ReaderParameters { AssemblyResolver = resolver });
TypeDefinition fast = module.GetType("UstAchae.Fast.Fast") ?? throw new Exception("Fast.cs is not in it.");
const string MadeName = "Calls";
if (fast.NestedTypes.Any(t => t.Name == MadeName))
{
    Console.WriteLine("Weave: done before.");
    return 0;
}
TypeSystem types = module.TypeSystem;
var made = new TypeDefinition("", MadeName, TypeAttributes.NestedAssembly | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, types.Object);
MethodDefinition Own(string name) => fast.Methods.Single(m => m.Name == name);
MethodDefinition infoOf = Own("InfoOf"), codeOf = Own("CodeOf"), living = Own("Living"), virtualInfo = Own("VirtualInfo"), virtualCode = Own("VirtualCode");
MethodReference typeFromHandle = module.ImportReference(infoOf.Parameters[0].ParameterType.Resolve().Methods.Single(m => m.Name == "GetTypeFromHandle"));
var written = fast.Methods.ToLookup(m => m.Name);
var stubs = new Dictionary<string, MethodReference?>();
int replaced = 0, uses = 0;

bool Plain(TypeReference type)
{
    if (type.IsPrimitive)
        return type.MetadataType is not (MetadataType.Boolean or MetadataType.Char);
    TypeDefinition? is_ = type.Resolve();
    return is_ is { IsValueType: true } && !type.IsGenericInstance && (is_.IsEnum || is_.Fields.Where(f => !f.IsStatic).All(f => Plain(f.FieldType)));
}
bool Unity(TypeReference type)
{
    for (TypeDefinition? t = type.Resolve(); t != null; t = t.BaseType?.Resolve())
    {
        if (t.FullName == "UnityEngine.Object")
            return true;
    }
    return false;
}
// As it goes over: a bool is one byte, an enum its number, an object its address.
TypeReference Over(TypeReference type) => type.MetadataType == MetadataType.Boolean ? types.Byte
    : type.Resolve() is { IsEnum: true } e ? module.ImportReference(e.Fields.First(f => !f.IsStatic).FieldType)
    : type.IsValueType ? module.ImportReference(type) : types.IntPtr;

MethodReference? Straight(MethodReference reference, MethodDefinition to)
{
    if (!listed.TryGetValue(to.DeclaringType.Name, out string[]? names) || !names.Any(n => n == to.Name || n == $"{to.Name}({string.Join(",", to.Parameters.Select(p => p.ParameterType.Name))})"))
        return null;
    if (to.HasThis && to.DeclaringType.IsValueType || to.HasThis && !Unity(to.DeclaringType) || to.HasGenericParameters || to.DeclaringType.HasGenericParameters)
        return null;
    if (to.ReturnType.MetadataType != MetadataType.Boolean && !Plain(to.ReturnType))
        return null;
    if (to.Parameters.Any(p => p.ParameterType.IsByReference || !Plain(p.ParameterType) && p.ParameterType.MetadataType != MetadataType.Boolean && !Unity(p.ParameterType)))
        return null;
    var fields = to.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldsfld && i.Operand is FieldReference { Name: var n } && n.StartsWith("NativeMethodInfoPtr_")).Select(i => (FieldReference)i.Operand).Distinct().ToList();
    if (fields.Count != 1)
        return null;
    bool turned = to.Body.Instructions.Any(i => i.Operand is MethodReference { Name: "il2cpp_object_get_virtual_method" });

    var home = new TypeDefinition("", $"C{made.NestedTypes.Count}", TypeAttributes.NestedAssembly | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit, types.Object);
    var info = new FieldDefinition("Info", FieldAttributes.Assembly | FieldAttributes.Static | FieldAttributes.InitOnly, types.IntPtr);
    var code = new FieldDefinition("Code", FieldAttributes.Assembly | FieldAttributes.Static | FieldAttributes.InitOnly, types.IntPtr);
    home.Fields.Add(info);
    home.Fields.Add(code);
    var start = new MethodDefinition(".cctor", MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig | MethodAttributes.SpecialName | MethodAttributes.RTSpecialName, types.Void);
    ILProcessor s = start.Body.GetILProcessor();
    s.Emit(OpCodes.Ldtoken, module.ImportReference(to.DeclaringType));
    s.Emit(OpCodes.Call, typeFromHandle);
    s.Emit(OpCodes.Ldstr, fields[0].Name);
    s.Emit(OpCodes.Call, infoOf);
    s.Emit(OpCodes.Dup);
    s.Emit(OpCodes.Stsfld, info);
    s.Emit(OpCodes.Call, codeOf);
    s.Emit(OpCodes.Stsfld, code);
    s.Emit(OpCodes.Ret);
    home.Methods.Add(start);

    var stub = new MethodDefinition(to.DeclaringType.Name + "_" + to.Name, MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig, module.ImportReference(to.ReturnType));
    if (to.HasThis)
        stub.Parameters.Add(new ParameterDefinition("self", ParameterAttributes.None, module.ImportReference(to.DeclaringType)));
    foreach (ParameterDefinition p in to.Parameters)
        stub.Parameters.Add(new ParameterDefinition(p.Name, ParameterAttributes.None, module.ImportReference(p.ParameterType)));
    stub.Body.InitLocals = true;
    ILProcessor il = stub.Body.GetILProcessor();
    Instruction slow = il.Create(OpCodes.Nop);
    il.Emit(OpCodes.Ldsfld, code);
    il.Emit(OpCodes.Brfalse, slow);
    var at = new VariableDefinition?[stub.Parameters.Count];
    for (int i = 0; i < stub.Parameters.Count; i++)
    {
        if (stub.Parameters[i].ParameterType.IsValueType || stub.Parameters[i].ParameterType.IsPrimitive)
            continue;
        stub.Body.Variables.Add(at[i] = new VariableDefinition(types.IntPtr));
        il.Emit(OpCodes.Ldarg, stub.Parameters[i]);
        il.Emit(OpCodes.Call, living);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Stloc, at[i]);
        il.Emit(OpCodes.Brfalse, slow);
    }
    VariableDefinition? own = null;
    if (turned)
    {
        stub.Body.Variables.Add(own = new VariableDefinition(types.IntPtr));
        il.Emit(OpCodes.Ldloc, at[0]);
        il.Emit(OpCodes.Ldsfld, info);
        il.Emit(OpCodes.Call, virtualInfo);
        il.Emit(OpCodes.Stloc, own);
    }
    var site = new CallSite(Over(to.ReturnType)) { CallingConvention = MethodCallingConvention.C };
    for (int i = 0; i < stub.Parameters.Count; i++)
    {
        if (at[i] != null)
            il.Emit(OpCodes.Ldloc, at[i]);
        else
            il.Emit(OpCodes.Ldarg, stub.Parameters[i]);
        site.Parameters.Add(new ParameterDefinition(Over(stub.Parameters[i].ParameterType)));
    }
    site.Parameters.Add(new ParameterDefinition(types.IntPtr));
    if (own != null)
    {
        il.Emit(OpCodes.Ldloc, own);
        il.Emit(OpCodes.Ldloc, own);
        il.Emit(OpCodes.Call, virtualCode);
    }
    else
    {
        il.Emit(OpCodes.Ldsfld, info);
        il.Emit(OpCodes.Ldsfld, code);
    }
    il.Emit(OpCodes.Calli, site);
    if (to.ReturnType.MetadataType == MetadataType.Boolean)
    {
        il.Emit(OpCodes.Ldc_I4_0);
        il.Emit(OpCodes.Cgt_Un);
    }
    il.Emit(OpCodes.Ret);
    il.Append(slow);
    foreach (ParameterDefinition p in stub.Parameters)
        il.Emit(OpCodes.Ldarg, p);
    il.Emit(to.HasThis ? OpCodes.Callvirt : OpCodes.Call, reference);
    il.Emit(OpCodes.Ret);
    home.Methods.Add(stub);
    made.NestedTypes.Add(home);
    return stub;
}

MethodReference? For(MethodReference reference, bool making)
{
    string key = (making ? "new " : "") + reference.FullName;
    if (stubs.TryGetValue(key, out MethodReference? known))
        return known;
    if (reference is GenericInstanceMethod || reference.DeclaringType.IsGenericInstance || reference.DeclaringType.Scope == module || !reference.DeclaringType.FullName.StartsWith("UnityEngine.") || reference.Resolve() is not { HasBody: true } to)
        return stubs[key] = null;
    string name = to.DeclaringType.Name + "_" + (to.IsConstructor ? "ctor" : to.Name);
    string[] takes = to.Parameters.Select(p => p.ParameterType.FullName).ToArray();
    if (to.HasThis && !making)
        takes = takes.Prepend(to.DeclaringType.FullName + (to.DeclaringType.IsValueType ? "&" : "")).ToArray();
    string gives = making ? to.DeclaringType.FullName : to.ReturnType.FullName;
    MethodReference? by = written[name].Concat(written[name + "_" + to.ReturnType.Name]).SingleOrDefault(m => m.ReturnType.FullName == gives && m.Parameters.Select(p => p.ParameterType.FullName).SequenceEqual(takes));
    return stubs[key] = by ?? (making || to.IsConstructor ? null : Straight(reference, to));
}

var all = module.GetTypes().SelectMany(t => t.Methods).Where(m => m.HasBody).ToList();
foreach (MethodDefinition method in all)
{
    foreach (Instruction i in method.Body.Instructions)
    {
        if (i.Operand is not MethodReference called || i.OpCode != OpCodes.Call && i.OpCode != OpCodes.Callvirt && i.OpCode != OpCodes.Newobj)
            continue;
        MethodReference? by = For(called, i.OpCode == OpCodes.Newobj);
        if (by == null || by == method)
            continue;
        i.OpCode = OpCodes.Call;
        i.Operand = by;
        uses++;
    }
}
replaced = stubs.Values.Count(v => v != null);
fast.NestedTypes.Add(made);
module.Write(path);
Console.WriteLine($"Weave: {uses} calls to {replaced} of the game's functions made straight ({made.NestedTypes.Count} at their address).");
return 0;
