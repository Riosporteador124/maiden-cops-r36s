using System;
using System.IO;
using System.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

if (args.Length != 3)
    throw new ArgumentException("Usage: PatchManaged <input-Assembly-CSharp.dll> <MaidenCopsLocal.dll> <output-Assembly-CSharp.dll>");

using var resolver = new DefaultAssemblyResolver();
resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);
resolver.AddSearchDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
using var game = ModuleDefinition.ReadModule(args[0], new ReaderParameters { AssemblyResolver = resolver });
using var helper = ModuleDefinition.ReadModule(args[1]);
var localType = helper.Types.Single(t => t.Name == "MaidenCopsLocal");

TypeDefinition TypeDef(string fullName)
{
    var m = game.GetTypes().SingleOrDefault(t => t.FullName == fullName);
    return m ?? throw new InvalidOperationException($"Type not found: {fullName}");
}

MethodDefinition Method(string typeName, string methodName)
{
    var m = TypeDef(typeName).Methods.SingleOrDefault(x => x.Name == methodName);
    return m ?? throw new InvalidOperationException($"Method not found: {typeName}.{methodName}");
}

MethodReference Local(string name) =>
    game.ImportReference(localType.Methods.Single(m => m.Name == name));

void MakeVoidNoop(string typeName, string methodName)
{
    var m = Method(typeName, methodName);
    m.Body = new MethodBody(m);
    m.Body.GetILProcessor().Emit(OpCodes.Ret);
}

void MakeBoolReturn(string typeName, string methodName, bool val)
{
    var m = Method(typeName, methodName);
    m.Body = new MethodBody(m);
    var il = m.Body.GetILProcessor();
    il.Emit(val ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
    il.Emit(OpCodes.Ret);
}

// 1. Neutralize Steamworks completely so SteamAPI.Init / RestartAppIfNecessary never quit the game.
foreach (var mn in new[] { "Awake", "OnEnable", "OnDestroy", "Update" })
    MakeVoidNoop("SteamManager", mn);
MakeBoolReturn("SteamManager", "get_Initialized", false);
foreach (var mn in new[] { "InitAchievementSteam", "UnlockAchievement", "ResetAchievement" })
    MakeVoidNoop("SteamAchievements", mn);
foreach (var mn in new[] { "Awake", "Start", "OnSceneLoaded" })
    MakeVoidNoop("PauseOnSteamOverlay", mn);

// 2. ResolutionManager: initialize console profile on Awake and skip Screen.SetResolution calls.
{
    var rm = TypeDef("Pippin.tool.ResolutionManager");
    var awake = rm.Methods.Single(m => m.Name == "Awake");
    awake.Body.GetILProcessor().InsertBefore(awake.Body.Instructions[0], Instruction.Create(OpCodes.Call, Local("Initialize")));

    int setResCount = 0;
    foreach (var md in rm.Methods.Concat(rm.NestedTypes.SelectMany(nt => nt.Methods)))
    {
        if (!md.HasBody) continue;
        foreach (var ins in md.Body.Instructions)
        {
            if (ins.OpCode == OpCodes.Call && ins.Operand is MethodReference mr &&
                mr.DeclaringType.FullName == "UnityEngine.Screen" && mr.Name == "SetResolution" &&
                mr.Parameters.Count == 3)
            {
                ins.Operand = Local("SafeSetResolution");
                setResCount++;
            }
        }
    }
    if (setResCount < 1)
        throw new InvalidOperationException("Expected Screen.SetResolution in Pippin.tool.ResolutionManager");
    // Avoid ArgumentOutOfRangeException on non-16:9 native handheld panels (e.g. 480x480 / 554x416)
    var verifyRes = rm.Methods.SingleOrDefault(m => m.Name == "VerifyCurrentResolution");
    if (verifyRes != null)
    {
        verifyRes.Body = new MethodBody(verifyRes);
        verifyRes.Body.GetILProcessor().Emit(OpCodes.Ret);
    }
}

// 3. Pippin.SaveGame.Save.Awake: ensure persistentDataPath exists and initialize profile early.
{
    var saveAwake = Method("Pippin.SaveGame.Save", "Awake");
    var il = saveAwake.Body.GetILProcessor();
    il.InsertBefore(saveAwake.Body.Instructions[0], Instruction.Create(OpCodes.Call, Local("Initialize")));
}

// 4. Pippin.UI.VSync: keep vSyncCount = 0 (host paces frames).
{
    var vs = TypeDef("Pippin.UI.VSync");
    int vsyncCount = 0;
    foreach (var md in vs.Methods)
    {
        if (!md.HasBody) continue;
        foreach (var ins in md.Body.Instructions)
        {
            if (ins.OpCode == OpCodes.Call && ins.Operand is MethodReference mr &&
                mr.DeclaringType.FullName == "UnityEngine.QualitySettings" && mr.Name == "set_vSyncCount")
            {
                ins.Operand = Local("SafeSetVSync");
                vsyncCount++;
            }
        }
    }
    if (vsyncCount < 1)
        throw new InvalidOperationException("Expected QualitySettings.set_vSyncCount in Pippin.UI.VSync");
}

// 5. Fix upstream NullReferenceException in JoystickControl.get_SaveSettingsJoyStick():
//    set_DeviceId() calls BindActionJoystick() -> PersistingKeyActions() -> get_SaveSettingsJoyStick()
//    BEFORE assigning ActionsJoystick.Device, so get_Device() is null on first controller attach.
//    When get_Device() is null, fall back to InControl.InputManager.get_ActiveDevice().
{
    var jc = TypeDef("Pippin.Controler.JoystickControl");
    var getter = jc.Methods.Single(m => m.Name == "get_SaveSettingsJoyStick");
    var il = getter.Body.GetILProcessor();
    var getDevCall = getter.Body.Instructions.Single(ins =>
        ins.OpCode == OpCodes.Callvirt && ins.Operand is MethodReference mr &&
        mr.Name == "get_Device");
    var getActiveDevRef = game.GetTypes()
        .SelectMany(t => t.Methods)
        .Where(m => m.HasBody)
        .SelectMany(m => m.Body.Instructions)
        .Select(i => i.Operand as MethodReference)
        .FirstOrDefault(mr => mr != null && mr.DeclaringType.FullName == "InControl.InputManager" && mr.Name == "get_ActiveDevice")
        ?? throw new InvalidOperationException("InControl.InputManager.get_ActiveDevice reference not found");

    var afterGetDev = getDevCall.Next ?? throw new InvalidOperationException("Expected instruction after get_Device");
    il.InsertAfter(getDevCall, Instruction.Create(OpCodes.Dup));
    var dupIns = getDevCall.Next;
    var brIns = Instruction.Create(OpCodes.Brtrue_S, afterGetDev);
    var popIns = Instruction.Create(OpCodes.Pop);
    var callActive = Instruction.Create(OpCodes.Call, getActiveDevRef);
    il.InsertAfter(dupIns, brIns);
    il.InsertAfter(brIns, popIns);
    il.InsertAfter(popIns, callActive);
}

// 6. Default Bloom and CRT to OFF on first run so Options checkboxes match the handheld profile
//    and Start()/WaitFrames(2) does not re-enable heavy PostProcessing/CRT passes.
foreach (var typeName in new[] { "Pippin.UI.PostProcess", "Pippin.UI.CRT" })
{
    var check = Method(typeName, "Check");
    bool patchedStr = false, patchedBool = false;
    foreach (var ins in check.Body.Instructions)
    {
        if (!patchedStr && ins.OpCode == OpCodes.Ldstr && (string)ins.Operand == "true")
        {
            ins.Operand = "false";
            patchedStr = true;
        }
        else if (patchedStr && !patchedBool && ins.OpCode == OpCodes.Ldc_I4_1)
        {
            ins.OpCode = OpCodes.Ldc_I4_0;
            patchedBool = true;
            break;
        }
    }
    if (!patchedStr || !patchedBool)
        throw new InvalidOperationException($"Expected default 'true' in {typeName}.Check()");
}

// 7. CameraFitPolygon2D.LateUpdate: stop upstream Scale!=1 bug from rebuilding PolygonCollider2D every second.
//    Start() already calls UpdatePolygonCollider() once for the fixed console resolution.
MakeVoidNoop("CameraFitPolygon2D", "LateUpdate");

// 8. Pippin.tool.AnimationSprite.Update: skip off-screen world SpriteRenderer updates (~550+ off-screen props/fires in Stage 1).
//    UI Image instances have _renderer == null so ShouldSkipRenderer returns false and UI animates normally.
{
    var t = TypeDef("Pippin.tool.AnimationSprite");
    var rendererField = t.Fields.Single(f => f.Name == "_renderer");
    var update = t.Methods.Single(m => m.Name == "Update");
    var il = update.Body.GetILProcessor();
    var first = update.Body.Instructions[0];
    il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
    il.InsertBefore(first, Instruction.Create(OpCodes.Ldfld, rendererField));
    il.InsertBefore(first, Instruction.Create(OpCodes.Call, Local("ShouldSkipRenderer")));
    il.InsertBefore(first, Instruction.Create(OpCodes.Brfalse_S, first));
    il.InsertBefore(first, Instruction.Create(OpCodes.Ret));
}

// 9. Pippin.tool.SortOrderSpriteRenderer.Update: skip off-screen sortingOrder updates every frame
//    and avoid redundant native Renderer.set_sortingOrder writes when the value is unchanged.
{
    var t = TypeDef("Pippin.tool.SortOrderSpriteRenderer");
    var rField = t.Fields.Single(f => f.Name == "renderder");
    var pField = t.Fields.Single(f => f.Name == "_particle");
    var update = t.Methods.Single(m => m.Name == "Update");
    var setSort = Local("SetSortOrderIfChanged");
    foreach (var ins in update.Body.Instructions)
    {
        if ((ins.OpCode == OpCodes.Callvirt || ins.OpCode == OpCodes.Call) &&
            ins.Operand is MethodReference mr &&
            mr.DeclaringType.FullName == "UnityEngine.Renderer" && mr.Name == "set_sortingOrder")
        {
            ins.OpCode = OpCodes.Call;
            ins.Operand = setSort;
        }
    }
    var il = update.Body.GetILProcessor();
    var first = update.Body.Instructions[0];
    il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
    il.InsertBefore(first, Instruction.Create(OpCodes.Ldfld, rField));
    il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
    il.InsertBefore(first, Instruction.Create(OpCodes.Ldfld, pField));
    il.InsertBefore(first, Instruction.Create(OpCodes.Call, Local("ShouldSkipSortOrder")));
    il.InsertBefore(first, Instruction.Create(OpCodes.Brfalse_S, first));
    il.InsertBefore(first, Instruction.Create(OpCodes.Ret));
}

// 10. Pippin.tool.CameraSortOrder.SortOrderByPosition: replace O(1000) Vector2.Distance/Math.Sqrt
//     linear scan (~21.5% of UnityMain CPU time on RK3326!) with mathematically identical O(1) lookup.
{
    var t = TypeDef("Pippin.tool.CameraSortOrder");
    var segField = t.Fields.Single(f => f.Name == "_segment");
    var divField = t.Fields.Single(f => f.Name == "_divisor");
    var m = t.Methods.Single(x => x.Name == "SortOrderByPosition");
    m.Body = new MethodBody(m);
    var il = m.Body.GetILProcessor();
    il.Emit(OpCodes.Ldarg_0);
    il.Emit(OpCodes.Ldfld, segField);
    il.Emit(OpCodes.Ldarg_0);
    il.Emit(OpCodes.Ldfld, divField);
    il.Emit(OpCodes.Ldarg_1);
    il.Emit(OpCodes.Call, Local("FastSortOrderByPosition"));
    il.Emit(OpCodes.Ret);
}

// 11. Pippin.tool.SortOrderParticleSystem.Update: skip off-screen particles and unchanged sortingOrder writes.
{
    var t = TypeDef("Pippin.tool.SortOrderParticleSystem");
    var rField = t.Fields.Single(f => f.Name == "renderder");
    var update = t.Methods.Single(m => m.Name == "Update");
    var setSort = Local("SetSortOrderIfChanged");
    foreach (var ins in update.Body.Instructions)
    {
        if ((ins.OpCode == OpCodes.Callvirt || ins.OpCode == OpCodes.Call) &&
            ins.Operand is MethodReference mr &&
            mr.DeclaringType.FullName == "UnityEngine.Renderer" && mr.Name == "set_sortingOrder")
        {
            ins.OpCode = OpCodes.Call;
            ins.Operand = setSort;
        }
    }
    var il = update.Body.GetILProcessor();
    var first = update.Body.Instructions[0];
    il.InsertBefore(first, Instruction.Create(OpCodes.Ldarg_0));
    il.InsertBefore(first, Instruction.Create(OpCodes.Ldfld, rField));
    il.InsertBefore(first, Instruction.Create(OpCodes.Call, Local("ShouldSkipRenderer")));
    il.InsertBefore(first, Instruction.Create(OpCodes.Brfalse_S, first));
    il.InsertBefore(first, Instruction.Create(OpCodes.Ret));
}

// 12. Cache per-frame Component.GetComponent<SpriteSortOrderCameraAditionalValue>() and avoid
//     redundant Renderer.set_sortingOrder across Player, Biker, Enemy, DulaBiker, and NPC states.
{
    var cachedOpen = Local("CachedGetSortAdd");
    var setSort = Local("SetSortOrderIfChanged");
    int cachedCalls = 0, sortCalls = 0;
    foreach (var typeName in new[] {
        "Pippin.Personagem.stateMachine.state.PlayerBaseState",
        "Pippin.Personagem.PlayerBikerBaseState",
        "Pippin.Personagem.stateMachine.EnemyBaseState",
        "Pippin.Personagem.stateMachine.EnemyDulaBikerBaseState",
        "Pippin.Personagem.stateMachine.NPCBaseState",
    })
    {
        var m = Method(typeName, "ChangeSpriteSortOrder");
        foreach (var ins in m.Body.Instructions)
        {
            if ((ins.OpCode == OpCodes.Callvirt || ins.OpCode == OpCodes.Call) &&
                ins.Operand is GenericInstanceMethod gim &&
                gim.DeclaringType.FullName == "UnityEngine.Component" &&
                gim.Name == "GetComponent" &&
                gim.GenericArguments.Count == 1 &&
                gim.GenericArguments[0].FullName == "Pippin.Personagem.SpriteSortOrderCameraAditionalValue")
            {
                var closed = new GenericInstanceMethod(cachedOpen);
                closed.GenericArguments.Add(gim.GenericArguments[0]);
                ins.OpCode = OpCodes.Call;
                ins.Operand = closed;
                cachedCalls++;
            }
            else if ((ins.OpCode == OpCodes.Callvirt || ins.OpCode == OpCodes.Call) &&
                     ins.Operand is MethodReference mr &&
                     mr.DeclaringType.FullName == "UnityEngine.Renderer" && mr.Name == "set_sortingOrder")
            {
                ins.OpCode = OpCodes.Call;
                ins.Operand = setSort;
                sortCalls++;
            }
        }
    }
    if (cachedCalls < 5 || sortCalls < 5)
        throw new InvalidOperationException($"Expected >=5 cached GetComponent and set_sortingOrder patches, got {cachedCalls}/{sortCalls}");
}

// 13. Pippin.tool.HiddenCursor.Update: console has no mouse; cursor is hidden once in Initialize().
MakeVoidNoop("Pippin.tool.HiddenCursor", "Update");

// 14. Ensure D-Pad ("las flechas") ALWAYS walks alongside Left Analog Stick across all devices & existing saves
{
    var jc = TypeDef("Pippin.Controler.JoystickControl");
    var ajField = jc.Fields.Single(f => f.Name == "ActionsJoystick");
    var ensureDpad = Local("EnsureDpadMoveBindings");
    foreach (var mn in new[] { "BindActionJoystick", "LoadKeyActions" })
    {
        var m = jc.Methods.Single(x => x.Name == mn);
        var il = m.Body.GetILProcessor();
        foreach (var ret in m.Body.Instructions.Where(i => i.OpCode == OpCodes.Ret).ToList())
        {
            il.InsertBefore(ret, Instruction.Create(OpCodes.Ldarg_0));
            il.InsertBefore(ret, Instruction.Create(OpCodes.Ldfld, ajField));
            il.InsertBefore(ret, Instruction.Create(OpCodes.Call, ensureDpad));
        }
    }
}

// 15. PBKDF2 key-cached StringCipher (100% compatible with original saves; cuts 500-1300 ms save/load stalls to <1 ms)
{
    var sc = TypeDef("Pippin.SaveGame.EncryptStringSample.StringCipher");
    foreach (var (mn, target) in new[] { ("Encrypt", "FastEncrypt"), ("Decrypt", "FastDecrypt") })
    {
        var m = sc.Methods.Single(x => x.Name == mn);
        m.Body = new MethodBody(m);
        var il = m.Body.GetILProcessor();
        il.Emit(OpCodes.Ldarg_0);
        il.Emit(OpCodes.Ldarg_1);
        il.Emit(OpCodes.Call, Local(target));
        il.Emit(OpCodes.Ret);
    }
}

Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[2]))!);
game.Write(args[2]);
Console.WriteLine("Patched Maiden Cops Assembly-CSharp.dll successfully -> " + args[2]);
