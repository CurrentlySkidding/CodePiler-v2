using System.Buffers.Binary;
using CodePiler.Core.Emulation;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace CodePiler.Core.Deobfuscation;

// generic reverse-VM: recovers DynamicMethod/DynamicILInfo hidden bodies and detects/devirtualizes bytecode VMs
class VmRecoverer(ModuleDefMD module, Emulator emu, ILog log, CancellationToken ct)
{
    public int BodiesRecovered { get; private set; }
    public int VmsDetected { get; private set; }
    public int VmCallsDevirted { get; private set; }
    public HashSet<MethodDef> Used { get; } = new();

    public void Run()
    {
        RecoverDynamicBodies();
        var vms = FindVmDispatchers();
        VmsDetected = vms.Count;
        if (vms.Count > 0)
        {
            DevirtualizeConstantCalls(vms);
            log.Write($"  reverse-VM: {vms.Count} dispatcher(s), devirtualized {VmCallsDevirted} constant call(s)", LogLevel.Good);
        }
        if (BodiesRecovered > 0)
            log.Write($"  reverse-VM: recovered {BodiesRecovered} hidden method body/bodies", LogLevel.Good);
    }

    void RecoverDynamicBodies()
    {
        // run .cctors on types that hold static delegate fields or reference DynamicMethod
        foreach (var t in module.GetTypes().ToList())
        {
            ct.ThrowIfCancellationRequested();
            var cctor = t.FindStaticConstructor();
            if (cctor?.Body == null) continue;
            bool interesting = t.Fields.Any(f => f.IsStatic && IsDelegateType(f.FieldType))
                || cctor.Body.Instructions.Any(i => i.Operand?.ToString()?.Contains("DynamicMethod") == true);
            if (!interesting) continue;
            try { emu.InitType(t); }
            catch (OperationCanceledException) { throw; }
            catch { }
        }

        foreach (var t in module.GetTypes().ToList())
        {
            foreach (var m in t.Methods)
            {
                ct.ThrowIfCancellationRequested();
                if (m.Body == null || m.IsConstructor) continue;
                if (TryRecoverStub(m)) BodiesRecovered++;
            }
        }
    }

    bool TryRecoverStub(MethodDef m)
    {
        var il = m.Body.Instructions;
        if (il.Count > 24 || m.Body.ExceptionHandlers.Count > 0) return false;

        FieldDef delField = null;
        bool hasInvoke = false;
        foreach (var ins in il)
        {
            switch (ins.OpCode.Code)
            {
                case Code.Nop or Code.Ldarg or Code.Ldarg_0 or Code.Ldarg_1 or Code.Ldarg_2 or Code.Ldarg_3 or Code.Ldarg_S or Code.Ret:
                    break;
                case Code.Ldsfld when ins.Operand is IField f:
                    if (delField != null) return false;
                    delField = f.ResolveFieldDef();
                    break;
                case Code.Callvirt when ins.Operand is IMethod im && im.Name == "Invoke":
                    hasInvoke = true;
                    break;
                default:
                    return false;
            }
        }
        if (!hasInvoke || delField == null || !emu.TryGetStatic(delField, out var val)) return false;

        if (val.Obj is FakeDynamicDelegate fd)
        {
            var body = RebuildBody(m, fd.Dm);
            if (body == null) return false;
            m.Body = body;
            return true;
        }
        if (val.Obj is EmuDelegate ed && ed.Method != null)
        {
            var body = new CilBody { InitLocals = true };
            foreach (var p in m.Parameters) body.Instructions.Add(new Instruction(OpCodes.Ldarg, p));
            body.Instructions.Add(new Instruction(OpCodes.Call, ed.Method));
            body.Instructions.Add(new Instruction(OpCodes.Ret));
            body.SimplifyMacros(m.Parameters);
            body.OptimizeMacros();
            m.Body = body;
            return true;
        }
        return false;
    }

    CilBody RebuildBody(MethodDef target, FakeDynamicMethod dm)
    {
        if (dm.Code is { Length: > 0 } code)
            return DecodeRawIl(target, dm, code);
        if (dm.Emitted.Count > 0)
            return RebuildEmittedIl(target, dm);
        return null;
    }

    CilBody DecodeRawIl(MethodDef target, FakeDynamicMethod dm, byte[] code)
    {
        var body = new CilBody { InitLocals = true };
        if (dm.LocalSig is { Length: > 0 } lsig)
        {
            try
            {
                var sig = SignatureReader.ReadSig(module, lsig) as LocalSig;
                if (sig != null)
                    foreach (var lt in sig.Locals) body.Variables.Add(new Local(lt));
            }
            catch { }
        }

        var byOffset = new Dictionary<int, Instruction>();
        var branches = new List<(Instruction Ins, int Target)>();
        var switches = new List<(Instruction Ins, int[] Targets)>();

        int pos = 0;
        while (pos < code.Length)
        {
            int off = pos;
            byte b = code[pos++];
            OpCode op = b == 0xFE && pos < code.Length
                ? OpCodes.TwoByteOpCodes[code[pos++]]
                : OpCodes.OneByteOpCodes[b];
            if (op == null) return null;

            object operand = null;
            switch (op.OperandType)
            {
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                {
                    int delta = (sbyte)code[pos++];
                    var ins = new Instruction(op);
                    branches.Add((ins, pos + delta));
                    AddIns(ins, off);
                    continue;
                }
                case OperandType.InlineBrTarget:
                {
                    int delta = BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(pos, 4));
                    pos += 4;
                    var ins = new Instruction(op);
                    branches.Add((ins, pos + delta));
                    AddIns(ins, off);
                    continue;
                }
                case OperandType.ShortInlineI:
                    operand = op.Code == Code.Ldc_I4_S ? (object)(sbyte)code[pos++] : code[pos++];
                    break;
                case OperandType.InlineI:
                    operand = BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(pos, 4));
                    pos += 4;
                    break;
                case OperandType.InlineI8:
                    operand = BinaryPrimitives.ReadInt64LittleEndian(code.AsSpan(pos, 8));
                    pos += 8;
                    break;
                case OperandType.ShortInlineR:
                    operand = BinaryPrimitives.ReadSingleLittleEndian(code.AsSpan(pos, 4));
                    pos += 4;
                    break;
                case OperandType.InlineR:
                    operand = BinaryPrimitives.ReadDoubleLittleEndian(code.AsSpan(pos, 8));
                    pos += 8;
                    break;
                case OperandType.ShortInlineVar:
                    operand = ResolveVar(op, code[pos++], target, body);
                    break;
                case OperandType.InlineVar:
                    operand = ResolveVar(op, BinaryPrimitives.ReadUInt16LittleEndian(code.AsSpan(pos, 2)), target, body);
                    pos += 2;
                    break;
                case OperandType.InlineString:
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                {
                    int tok = BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(pos, 4));
                    pos += 4;
                    if (!dm.Tokens.TryGetValue(tok, out operand)) return null;
                    break;
                }
                case OperandType.InlineSig:
                {
                    int tok = BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(pos, 4));
                    pos += 4;
                    if (!dm.Tokens.TryGetValue(tok, out var raw) || raw is not byte[] sigBytes) return null;
                    var msig = SignatureReader.ReadSig(module, sigBytes) as MethodSig;
                    operand = new StandAloneSigUser(msig);
                    break;
                }
                case OperandType.InlineSwitch:
                {
                    int count = BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(pos, 4));
                    pos += 4;
                    int baseOff = pos + count * 4;
                    var tOffs = new int[count];
                    for (int k = 0; k < count; k++)
                    {
                        tOffs[k] = baseOff + BinaryPrimitives.ReadInt32LittleEndian(code.AsSpan(pos, 4));
                        pos += 4;
                    }
                    var ins = new Instruction(op);
                    switches.Add((ins, tOffs));
                    AddIns(ins, off);
                    continue;
                }
                default:
                    return null;
            }
            AddIns(new Instruction(op, operand), off);
        }

        void AddIns(Instruction ins, int off)
        {
            byOffset[off] = ins;
            body.Instructions.Add(ins);
        }

        foreach (var (ins, to) in branches)
        {
            if (!byOffset.TryGetValue(to, out var tIns)) return null;
            ins.Operand = tIns;
        }
        foreach (var (ins, tos) in switches)
        {
            var arr = new Instruction[tos.Length];
            for (int k = 0; k < tos.Length; k++)
            {
                if (!byOffset.TryGetValue(tos[k], out arr[k])) return null;
            }
            ins.Operand = arr;
        }

        if (dm.Exceptions is { Length: >= 4 } ex)
            ReadExceptions(ex, byOffset, dm.Tokens, body);

        body.SimplifyMacros(target.Parameters);
        body.OptimizeMacros();
        return body;
    }

    static object ResolveVar(OpCode op, int idx, MethodDef target, CilBody body)
    {
        bool isArg = op.Code is Code.Ldarg or Code.Ldarg_S or Code.Ldarga or Code.Ldarga_S or Code.Starg or Code.Starg_S;
        if (isArg) return idx < target.Parameters.Count ? target.Parameters[idx] : null;
        while (body.Variables.Count <= idx) body.Variables.Add(new Local(target.Module.CorLibTypes.Object));
        return body.Variables[idx];
    }

    static void ReadExceptions(byte[] ex, Dictionary<int, Instruction> byOffset, Dictionary<int, object> tokens, CilBody body)
    {
        if (ex.Length < 4) return;
        bool fat = (ex[0] & 0x40) != 0;
        int size = (int)(BinaryPrimitives.ReadUInt32LittleEndian(ex) >> 8) & 0xFFFFFF;
        int pos = 4;
        int rec = fat ? 24 : 12;
        while (pos + rec <= Math.Min(ex.Length, size))
        {
            uint flags = fat ? BinaryPrimitives.ReadUInt32LittleEndian(ex.AsSpan(pos, 4)) : BinaryPrimitives.ReadUInt16LittleEndian(ex.AsSpan(pos, 2));
            int tryOff = fat ? BinaryPrimitives.ReadInt32LittleEndian(ex.AsSpan(pos + 4, 4)) : BinaryPrimitives.ReadUInt16LittleEndian(ex.AsSpan(pos + 2, 2));
            int tryLen = fat ? BinaryPrimitives.ReadInt32LittleEndian(ex.AsSpan(pos + 8, 4)) : ex[pos + 4];
            int hOff = fat ? BinaryPrimitives.ReadInt32LittleEndian(ex.AsSpan(pos + 12, 4)) : BinaryPrimitives.ReadUInt16LittleEndian(ex.AsSpan(pos + 5, 2));
            int hLen = fat ? BinaryPrimitives.ReadInt32LittleEndian(ex.AsSpan(pos + 16, 4)) : ex[pos + 7];
            int classOrFilter = BinaryPrimitives.ReadInt32LittleEndian(ex.AsSpan(pos + (fat ? 20 : 8), 4));
            pos += rec;

            var eh = new ExceptionHandler((ExceptionHandlerType)flags)
            {
                TryStart = byOffset.GetValueOrDefault(tryOff),
                TryEnd = byOffset.GetValueOrDefault(tryOff + tryLen),
                HandlerStart = byOffset.GetValueOrDefault(hOff),
                HandlerEnd = byOffset.GetValueOrDefault(hOff + hLen)
            };
            if (eh.HandlerType == ExceptionHandlerType.Catch && tokens.TryGetValue(classOrFilter, out var ctObj) && ctObj is ITypeDefOrRef tr)
                eh.CatchType = tr;
            else if (eh.HandlerType == ExceptionHandlerType.Filter)
                eh.FilterStart = byOffset.GetValueOrDefault(classOrFilter);
            body.ExceptionHandlers.Add(eh);
        }
    }

    static CilBody RebuildEmittedIl(MethodDef target, FakeDynamicMethod dm)
    {
        var body = new CilBody { InitLocals = true };
        foreach (var lt in dm.Locals) body.Variables.Add(new Local(lt ?? target.Module.CorLibTypes.Object));
        var map = new List<Instruction>(dm.Emitted.Count);
        foreach (var (op, arg) in dm.Emitted)
        {
            object resolved = arg is FakeLocal fl ? body.Variables[fl.Index] : arg;
            map.Add(new Instruction(op, resolved));
        }
        foreach (var ins in map)
        {
            if (ins.Operand is FakeLabel lbl && lbl.Offset >= 0 && lbl.Offset < map.Count)
                ins.Operand = map[lbl.Offset];
            body.Instructions.Add(ins);
        }
        body.SimplifyMacros(target.Parameters);
        body.OptimizeMacros();
        return body;
    }

    HashSet<MethodDef> FindVmDispatchers()
    {
        var vms = new HashSet<MethodDef>();
        foreach (var t in module.GetTypes())
        {
            foreach (var m in t.Methods)
            {
                if (m.Body == null || m.Body.Instructions.Count < 20) continue;
                var il = m.Body.Instructions;
                bool hasBigSwitch = false;
                bool hasBackBranch = false;
                bool readsBytecode = false;

                for (int i = 0; i < il.Count; i++)
                {
                    var c = il[i].OpCode.Code;
                    if (c == Code.Switch && il[i].Operand is IList<Instruction> ts && ts.Count >= 6)
                        hasBigSwitch = true;
                    if (il[i].Operand is Instruction target && il.IndexOf(target) < i)
                        hasBackBranch = true;
                    if (c is Code.Ldelem_U1 or Code.Ldelem_I4 or Code.Ldelem_U4 or Code.Ldind_U1 or Code.Ldind_I4
                        || (il[i].Operand is IMethod im && im.Name.String is "ReadByte" or "ReadInt32" or "ReadUInt32"))
                        readsBytecode = true;
                }
                if (hasBigSwitch && hasBackBranch && readsBytecode)
                    vms.Add(m);
            }
        }
        return vms;
    }

    void DevirtualizeConstantCalls(HashSet<MethodDef> vms)
    {
        // devirtualize 0-arg pure VM methods in-place
        foreach (var m in vms)
        {
            ct.ThrowIfCancellationRequested();
            if (!m.IsStatic || m.Parameters.Count != 0 || !m.HasReturnType || m.HasGenericParameters) continue;
            try
            {
                var val = emu.Call(m, null);
                var lit = new Instruction(OpCodes.Nop);
                if (!TryMakeLiteral(lit, m.ReturnType, val)) continue;
                var body = new CilBody();
                body.Instructions.Add(lit);
                body.Instructions.Add(new Instruction(OpCodes.Ret));
                m.Body = body;
                VmCallsDevirted++;
            }
            catch (OperationCanceledException) { throw; }
            catch { }
        }

        // also include 1-hop static wrappers that call a VM dispatcher
        var vmOrWrapper = new HashSet<MethodDef>(vms);
        foreach (var t in module.GetTypes())
            foreach (var m in t.Methods)
                if (m.IsStatic && m.Body != null && m.Body.Instructions.Any(i => i.Operand is IMethod im && vms.Contains(im.ResolveMethodDef())))
                    vmOrWrapper.Add(m);

        foreach (var t in module.GetTypes().ToList())
        {
            foreach (var m in t.Methods)
            {
                ct.ThrowIfCancellationRequested();
                if (m.Body == null || vmOrWrapper.Contains(m)) continue;
                var il = m.Body.Instructions;
                bool changed = false;
                for (int i = 0; i < il.Count; i++)
                {
                    if (il[i].OpCode.Code != Code.Call || il[i].Operand is not IMethod callee) continue;
                    var def = callee.ResolveMethodDef();
                    if (def == null || !vmOrWrapper.Contains(def) || !def.IsStatic || !def.HasReturnType) continue;

                    int argc = def.Parameters.Count;
                    var argIdx = new int[argc];
                    var args = new object[argc];
                    bool allConst = true;
                    int scan = i - 1;
                    for (int a = argc - 1; a >= 0; a--)
                    {
                        while (scan >= 0 && il[scan].OpCode.Code == Code.Nop) scan--;
                        if (scan < 0 || !TryLiteral(il[scan], out args[a])) { allConst = false; break; }
                        argIdx[a] = scan--;
                    }
                    if (!allConst) continue;

                    try
                    {
                        var val = emu.Call(def, (callee as MethodSpec)?.GenericInstMethodSig?.GenericArguments, args);
                        if (!TryMakeLiteral(il[i], def.ReturnType, val)) continue;
                        foreach (int idx in argIdx)
                        {
                            il[idx].OpCode = OpCodes.Nop;
                            il[idx].Operand = null;
                        }
                        Used.Add(def);
                        VmCallsDevirted++;
                        changed = true;
                    }
                    catch (OperationCanceledException) { throw; }
                    catch { }
                }
                if (changed) Folder.Fold(m);
            }
        }
    }

    static bool TryLiteral(Instruction ins, out object val)
    {
        switch (ins.OpCode.Code)
        {
            case Code.Ldc_I4: val = (int)ins.Operand; return true;
            case Code.Ldc_I4_S: val = (int)(sbyte)ins.Operand; return true;
            case Code.Ldc_I4_M1: val = -1; return true;
            case Code.Ldc_I4_0: val = 0; return true;
            case Code.Ldc_I4_1: val = 1; return true;
            case Code.Ldc_I4_2: val = 2; return true;
            case Code.Ldc_I4_3: val = 3; return true;
            case Code.Ldc_I4_4: val = 4; return true;
            case Code.Ldc_I4_5: val = 5; return true;
            case Code.Ldc_I4_6: val = 6; return true;
            case Code.Ldc_I4_7: val = 7; return true;
            case Code.Ldc_I4_8: val = 8; return true;
            case Code.Ldc_I8: val = (long)ins.Operand; return true;
            case Code.Ldc_R4: val = (float)ins.Operand; return true;
            case Code.Ldc_R8: val = (double)ins.Operand; return true;
            case Code.Ldstr: val = (string)ins.Operand; return true;
            case Code.Ldnull: val = null; return true;
            default: val = null; return false;
        }
    }

    static bool TryMakeLiteral(Instruction ins, TypeSig ret, object val)
    {
        if (ret.ElementType == ElementType.String && val is string s)
        {
            ins.OpCode = OpCodes.Ldstr;
            ins.Operand = s;
            return true;
        }
        if (ret.ElementType is ElementType.I4 or ElementType.Boolean or ElementType.Char or ElementType.U1 or ElementType.I1 or ElementType.I2 or ElementType.U2)
        {
            ins.OpCode = OpCodes.Ldc_I4;
            ins.Operand = Convert.ToInt32(val);
            return true;
        }
        if (ret.ElementType == ElementType.I8 && val is long l)
        {
            ins.OpCode = OpCodes.Ldc_I8;
            ins.Operand = l;
            return true;
        }
        if (ret.ElementType == ElementType.R8 && val is double d)
        {
            ins.OpCode = OpCodes.Ldc_R8;
            ins.Operand = d;
            return true;
        }
        return false;
    }

    static bool IsDelegateType(TypeSig t)
    {
        string fn = t?.FullName ?? "";
        return fn.StartsWith("System.Func") || fn.StartsWith("System.Action") || fn is "System.Delegate" or "System.MulticastDelegate";
    }
}
