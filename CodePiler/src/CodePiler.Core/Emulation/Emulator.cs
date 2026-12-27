using System.Reflection;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace CodePiler.Core.Emulation;

// runs target IL by hand so we never have to actually launch the sketchy thing
class Emulator
{
    class Body
    {
        public Instruction[] Code;
        public int[] Jump;
        public int[][] Switch;
        public List<(int TryStart, int TryEnd, int Handler, int HandlerEnd)> Finallys = new();
    }

    class Frame
    {
        public MethodDef Method;
        public Val[] Args, Locals, Stack;
        public int Sp;
        public IList<TypeSig> TypeArgs, MethodArgs;
        public Queue<int> Pending = new();
        public int LeaveTo;
        public bool Chill; // failed calls just return nothing

        public void Push(Val v) => Stack[Sp++] = v;
        public Val Pop() => Sp > 0 ? Stack[--Sp] : throw new EmuException("stack underflow");
    }

    readonly ModuleDef module;
    readonly CancellationToken token;
    readonly Dictionary<MethodDef, Body> bodies = new();
    readonly Dictionary<FieldDef, Val[]> statics = new();
    readonly Dictionary<TypeDef, Dictionary<FieldDef, int>> layouts = new();
    readonly HashSet<TypeDef> inited = new();
    readonly HashSet<TypeDef> broken = new();
    long steps;
    int depth;

    public Memory Mem { get; } = new();
    public long ImageBase { get; set; }
    public long StepLimit { get; set; } = 60_000_000;
    public List<byte[]> LoadedAssemblies { get; } = new();
    public uint PayloadEntry { get; private set; }

    public Emulator(ModuleDef module, CancellationToken token)
    {
        this.module = module;
        this.token = token;
    }

    public object Call(MethodDef m, IList<TypeSig> methodArgs, params object[] args)
    {
        steps = 0;
        depth = 0;
        EnsureInit(m.DeclaringType);
        return Run(m, args.Select(Conv.FromClr).ToArray(), null, methodArgs) is var v && v.Kind == ValKind.Obj
            ? v.Obj
            : Conv.ToClr(v, BclBridge.Find(Subst(m.MethodSig.RetType, null, methodArgs)) ?? typeof(object));
    }

    // for stuff the module cctor would call itself, otherwise it runs twice and undoes its own work
    public void SkipModuleInit() => inited.Add(module.GlobalType);

    public void InitType(TypeDef t) => EnsureInit(t);

    public bool TryGetStatic(FieldDef f, out Val v)
    {
        if (f != null && statics.TryGetValue(f, out var arr))
        {
            v = arr[0];
            return true;
        }
        v = Val.Null;
        return false;
    }

    // module cctors call a bunch of init junk (anti debug etc), some of it cant run. shrug it off and keep going
    public void RunModuleInit()
    {
        var cctor = module.GlobalType.FindStaticConstructor();
        inited.Add(module.GlobalType);
        if (cctor?.Body == null) return;

        steps = 0;
        depth = 0;
        try { Run(cctor, [], null, null, true); }
        catch (Exception ex) when (ex is not OperationCanceledException) { }
        steps = 0;
    }

    void EnsureInit(TypeDef t)
    {
        if (t == null) return;
        if (broken.Contains(t)) throw new EmuException("cctor failed for " + t.Name);
        if (!inited.Add(t)) return;
        if (t.IsGlobalModuleType)
        {
            RunModuleInit();
            return;
        }
        var cctor = t.FindStaticConstructor();
        if (cctor?.Body == null) return;
        try { Run(cctor, [], null, null); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            broken.Add(t);
            throw;
        }
    }

    Body GetBody(MethodDef m)
    {
        if (bodies.TryGetValue(m, out var b)) return b;
        if (m.Body == null) throw new EmuException("no body: " + m.Name);

        var code = m.Body.Instructions.ToArray();
        var at = new Dictionary<Instruction, int>();
        for (int i = 0; i < code.Length; i++) at[code[i]] = i;

        b = new Body { Code = code, Jump = new int[code.Length], Switch = new int[code.Length][] };
        for (int i = 0; i < code.Length; i++)
        {
            if (code[i].Operand is Instruction t) b.Jump[i] = at[t];
            else if (code[i].Operand is IList<Instruction> many) b.Switch[i] = many.Select(x => at[x]).ToArray();
        }
        foreach (var eh in m.Body.ExceptionHandlers)
            if (eh.HandlerType == ExceptionHandlerType.Finally)
                b.Finallys.Add((at[eh.TryStart], at[eh.TryEnd], at[eh.HandlerStart], eh.HandlerEnd == null ? code.Length : at[eh.HandlerEnd]));
        return bodies[m] = b;
    }

    static TypeSig Subst(TypeSig s, IList<TypeSig> ta, IList<TypeSig> ma)
    {
        switch (s?.RemovePinnedAndModifiers())
        {
            case GenericVar v: return ta != null && v.Number < ta.Count ? ta[(int)v.Number] : v;
            case GenericMVar v: return ma != null && v.Number < ma.Count ? ma[(int)v.Number] : v;
            case SZArraySig a: return new SZArraySig(Subst(a.Next, ta, ma));
            case ByRefSig r: return new ByRefSig(Subst(r.Next, ta, ma));
            case GenericInstSig g: return new GenericInstSig(g.GenericType, g.GenericArguments.Select(x => Subst(x, ta, ma)).ToList());
            case var other: return other;
        }
    }

    Dictionary<FieldDef, int> Layout(TypeDef t)
    {
        if (layouts.TryGetValue(t, out var map)) return map;
        map = new Dictionary<FieldDef, int>();
        for (var c = t; c != null; c = c.BaseType?.ResolveTypeDef())
        {
            if (c.Module != t.Module) break;
            foreach (var f in c.Fields)
                if (!f.IsStatic) map[f] = map.Count;
        }
        return layouts[t] = map;
    }

    EmuObject Make(TypeDef t, IList<TypeSig> ta)
    {
        var map = Layout(t);
        var o = new EmuObject { Type = t, Map = map, Fields = new Val[map.Count] };
        foreach (var (f, i) in map) o.Fields[i] = Default(Subst(f.FieldType, ta, null));
        return o;
    }

    Val Default(TypeSig s)
    {
        s = s?.RemovePinnedAndModifiers();
        if (s == null) return Val.Null;
        switch (s.ElementType)
        {
            case ElementType.Boolean or ElementType.Char or ElementType.I1 or ElementType.U1 or ElementType.I2 or ElementType.U2 or ElementType.I4 or ElementType.U4:
                return Val.I4(0);
            case ElementType.I8 or ElementType.U8:
                return Val.I8(0);
            case ElementType.R4 or ElementType.R8:
                return Val.R8(0);
            case ElementType.I or ElementType.U or ElementType.Ptr:
                return Val.Native(0);
        }
        if (s.IsValueType)
        {
            var td = s.ToTypeDefOrRef()?.ScopeType?.ResolveTypeDef();
            if (td != null && td.IsEnum) return Default(td.GetEnumUnderlyingType());
            if (td != null && td.Module == module) return Val.Of(Make(td, (s as GenericInstSig)?.GenericArguments));
            var clr = BclBridge.Find(s);
            if (clr != null) return Conv.FromClr(Activator.CreateInstance(clr));
        }
        return Val.Null;
    }

    static Val CopyVal(Val v)
    {
        if (v.Kind == ValKind.Obj && v.Obj is EmuObject { Type.IsValueType: true } o) v.Obj = o.Copy();
        return v;
    }

    Val[] StaticSlot(FieldDef f)
    {
        if (f == null) throw new EmuException("unknown field");
        if (f.Module != module) throw new EmuException("outside field " + f.FullName);
        EnsureInit(f.DeclaringType);
        if (!statics.TryGetValue(f, out var s)) statics[f] = s = [Default(f.FieldType)];
        return s;
    }

    Val LoadStatic(IField f)
    {
        switch (f.DeclaringType?.FullName + "." + f.Name)
        {
            case "System.BitConverter.IsLittleEndian": return Val.I4(1);
            case "System.String.Empty": return Val.Of("");
            case "System.IntPtr.Zero" or "System.UIntPtr.Zero": return Val.Native(0);
        }
        return CopyVal(StaticSlot(f.ResolveFieldDef())[0]);
    }

    static EmuObject Deref(Val v, string ctx = null)
    {
        if (v.Kind == ValKind.Ref) v = ((Slot)v.Obj).Get();
        return v.Obj as EmuObject ?? throw new EmuException("null ref" + (ctx != null ? $" ({ctx}, got {v.Kind}:{v.Obj?.GetType().Name ?? "null"})" : ""));
    }

    // sub-int storage has to wrap like the real thing
    Val Narrow(Val v, TypeSig t)
    {
        if (v.Kind == ValKind.Obj) return CopyVal(v);
        if (v.Kind != ValKind.I4) return v;
        t = t?.RemovePinnedAndModifiers();
        switch (t?.ElementType)
        {
            case ElementType.U1 or ElementType.Boolean: return Val.I4((byte)v.Bits);
            case ElementType.I1: return Val.I4((sbyte)v.Bits);
            case ElementType.U2 or ElementType.Char: return Val.I4((ushort)v.Bits);
            case ElementType.I2: return Val.I4((short)v.Bits);
            default: return v;
        }
    }

    Val Run(MethodDef m, Val[] args, IList<TypeSig> ta, IList<TypeSig> ma, bool chill = false)
    {
        if (++depth > 250) throw new EmuException("way too deep");
        var body = GetBody(m);
        var f = new Frame
        {
            Method = m,
            Args = args,
            TypeArgs = ta,
            MethodArgs = ma,
            Chill = chill,
            Stack = new Val[m.Body.MaxStack + 16],
            Locals = m.Body.Variables.Select(v => Default(Subst(v.Type, ta, ma))).ToArray()
        };
        try { return Loop(f, body); }
        catch (Exception ex) when (ex is IndexOutOfRangeException or InvalidCastException or NullReferenceException or ArgumentException or OverflowException)
        {
            throw new EmuException(m.Name + ": " + ex.Message);
        }
        finally { depth--; }
    }

    Val Loop(Frame f, Body body)
    {
        var code = body.Code;
        int ip = 0;
        while (true)
        {
            if (++steps > StepLimit) throw new EmuException("took too long");
            if ((steps & 0xFFFF) == 0) token.ThrowIfCancellationRequested();
            if (ip >= code.Length) throw new EmuException("ran off the end");

            var ins = code[ip];
            int next = ip + 1;
            var op = ins.OpCode.Code;

            switch (op)
            {
                case Code.Nop: case Code.Volatile: case Code.Unaligned: case Code.Readonly: case Code.Constrained: case Code.Break: break;

                case Code.Ldc_I4_M1: case Code.Ldc_I4_0: case Code.Ldc_I4_1: case Code.Ldc_I4_2: case Code.Ldc_I4_3: case Code.Ldc_I4_4:
                case Code.Ldc_I4_5: case Code.Ldc_I4_6: case Code.Ldc_I4_7: case Code.Ldc_I4_8: case Code.Ldc_I4_S: case Code.Ldc_I4:
                    f.Push(Val.I4(ins.GetLdcI4Value()));
                    break;
                case Code.Ldc_I8: f.Push(Val.I8((long)ins.Operand)); break;
                case Code.Ldc_R4: f.Push(Val.R8((float)ins.Operand)); break;
                case Code.Ldc_R8: f.Push(Val.R8((double)ins.Operand)); break;
                case Code.Ldstr: f.Push(Val.Of(ins.Operand as string ?? ins.Operand.ToString())); break;
                case Code.Ldnull: f.Push(Val.Null); break;

                case Code.Ldarg_0: case Code.Ldarg_1: case Code.Ldarg_2: case Code.Ldarg_3: case Code.Ldarg_S: case Code.Ldarg:
                    f.Push(CopyVal(f.Args[ins.GetParameterIndex()]));
                    break;
                case Code.Starg: case Code.Starg_S:
                    var ap = (Parameter)ins.Operand;
                    f.Args[ap.Index] = Narrow(f.Pop(), ap.Type);
                    break;
                case Code.Ldarga: case Code.Ldarga_S:
                    f.Push(Val.Ref(new ValSlot(f.Args, ((Parameter)ins.Operand).Index)));
                    break;
                case Code.Ldloc_0: case Code.Ldloc_1: case Code.Ldloc_2: case Code.Ldloc_3: case Code.Ldloc_S: case Code.Ldloc:
                    f.Push(CopyVal(f.Locals[ins.GetLocal(f.Method.Body.Variables).Index]));
                    break;
                case Code.Stloc_0: case Code.Stloc_1: case Code.Stloc_2: case Code.Stloc_3: case Code.Stloc_S: case Code.Stloc:
                    var loc = ins.GetLocal(f.Method.Body.Variables);
                    f.Locals[loc.Index] = Narrow(f.Pop(), loc.Type);
                    break;
                case Code.Ldloca: case Code.Ldloca_S:
                    f.Push(Val.Ref(new ValSlot(f.Locals, ((Local)ins.Operand).Index)));
                    break;

                case Code.Dup:
                    var top = f.Pop();
                    f.Push(top);
                    f.Push(CopyVal(top));
                    break;
                case Code.Pop: f.Pop(); break;

                case Code.Br: case Code.Br_S: next = body.Jump[ip]; break;
                case Code.Brtrue: case Code.Brtrue_S: if (f.Pop().IsTrue) next = body.Jump[ip]; break;
                case Code.Brfalse: case Code.Brfalse_S: if (!f.Pop().IsTrue) next = body.Jump[ip]; break;
                case Code.Switch:
                    uint pick = (uint)f.Pop().Bits;
                    if (pick < body.Switch[ip].Length) next = body.Switch[ip][pick];
                    break;
                case Code.Beq: case Code.Beq_S: case Code.Bne_Un: case Code.Bne_Un_S:
                case Code.Blt: case Code.Blt_S: case Code.Blt_Un: case Code.Blt_Un_S:
                case Code.Bgt: case Code.Bgt_S: case Code.Bgt_Un: case Code.Bgt_Un_S:
                case Code.Ble: case Code.Ble_S: case Code.Ble_Un: case Code.Ble_Un_S:
                case Code.Bge: case Code.Bge_S: case Code.Bge_Un: case Code.Bge_Un_S:
                {
                    var r = f.Pop();
                    var l = f.Pop();
                    if (Arith.Branch(op, l, r)) next = body.Jump[ip];
                    break;
                }

                case Code.Ceq: case Code.Cgt: case Code.Cgt_Un: case Code.Clt: case Code.Clt_Un:
                case Code.Add: case Code.Add_Ovf: case Code.Add_Ovf_Un: case Code.Sub: case Code.Sub_Ovf: case Code.Sub_Ovf_Un:
                case Code.Mul: case Code.Mul_Ovf: case Code.Mul_Ovf_Un: case Code.Div: case Code.Div_Un: case Code.Rem: case Code.Rem_Un:
                case Code.And: case Code.Or: case Code.Xor: case Code.Shl: case Code.Shr: case Code.Shr_Un:
                {
                    var r = f.Pop();
                    var l = f.Pop();
                    f.Push(Arith.Binary(op, l, r));
                    break;
                }
                case Code.Neg: case Code.Not: f.Push(Arith.Unary(op, f.Pop())); break;

                case Code.Leave: case Code.Leave_S:
                    f.Sp = 0;
                    f.LeaveTo = body.Jump[ip];
                    f.Pending.Clear();
                    foreach (var h in body.Finallys)
                        if (ip >= h.TryStart && ip < h.TryEnd && !(f.LeaveTo >= h.TryStart && f.LeaveTo < h.TryEnd))
                            f.Pending.Enqueue(h.Handler);
                    next = f.Pending.Count > 0 ? f.Pending.Dequeue() : f.LeaveTo;
                    break;
                case Code.Endfinally:
                    next = f.Pending.Count > 0 ? f.Pending.Dequeue() : f.LeaveTo;
                    break;

                case Code.Ret:
                    return f.Method.HasReturnType ? Narrow(f.Pop(), Subst(f.Method.ReturnType, f.TypeArgs, f.MethodArgs)) : Val.Null;

                case Code.Call: case Code.Callvirt: case Code.Newobj:
                {
                    var target = (IMethod)ins.Operand;
                    int back = f.Sp - target.MethodSig.Params.Count - (target.MethodSig.HasThis && op != Code.Newobj ? 1 : 0);
                    int d = depth;
                    try
                    {
                        if (op == Code.Newobj) DoNew(f, target);
                        else DoCall(f, target, op == Code.Callvirt);
                    }
                    catch (Exception ex) when (f.Chill && ex is not OperationCanceledException && steps < StepLimit)
                    {
                        f.Sp = back;
                        depth = d;
                        if (op == Code.Newobj) f.Push(Val.Null);
                        else if (target.MethodSig.RetType.ElementType != ElementType.Void) f.Push(Default(target.MethodSig.RetType));
                    }
                    break;
                }

                case Code.Ldsfld: f.Push(LoadStatic((IField)ins.Operand)); break;
                case Code.Ldsflda: f.Push(Val.Ref(new ValSlot(StaticSlot(((IField)ins.Operand).ResolveFieldDef()), 0))); break;
                case Code.Stsfld:
                {
                    var fd = ((IField)ins.Operand).ResolveFieldDef();
                    StaticSlot(fd)[0] = Narrow(f.Pop(), fd.FieldType);
                    break;
                }
                case Code.Ldfld: case Code.Ldflda:
                {
                    var o = Deref(f.Pop(), $"IL_{ins.Offset:X4} {op} {ins.Operand}");
                    int at = o.Map[((IField)ins.Operand).ResolveFieldDef()];
                    f.Push(op == Code.Ldfld ? CopyVal(o.Fields[at]) : Val.Ref(new ValSlot(o.Fields, at)));
                    break;
                }
                case Code.Stfld:
                {
                    var v = f.Pop();
                    var o = Deref(f.Pop(), $"IL_{ins.Offset:X4} {op} {ins.Operand}");
                    var fd = ((IField)ins.Operand).ResolveFieldDef();
                    o.Fields[o.Map[fd]] = Narrow(v, fd.FieldType);
                    break;
                }

                case Code.Newarr: f.Push(NewArray(Subst(((ITypeDefOrRef)ins.Operand).ToTypeSig(), f.TypeArgs, f.MethodArgs), f.Pop().Bits)); break;
                case Code.Ldlen:
                    f.Push(Val.Native(f.Pop().Obj switch { Array a => a.Length, EmuArray e => e.Items.Length, _ => throw new EmuException("ldlen on null") }));
                    break;
                case Code.Ldelem_I1: case Code.Ldelem_U1: case Code.Ldelem_I2: case Code.Ldelem_U2: case Code.Ldelem_I4: case Code.Ldelem_U4:
                case Code.Ldelem_I8: case Code.Ldelem_I: case Code.Ldelem_R4: case Code.Ldelem_R8: case Code.Ldelem_Ref: case Code.Ldelem:
                {
                    int i = f.Pop().Int;
                    f.Push(f.Pop().Obj switch
                    {
                        Array a => Conv.Load(a, i),
                        EmuArray e => CopyVal(e.Items[i]),
                        _ => throw new EmuException("null array")
                    });
                    break;
                }
                case Code.Stelem_I1: case Code.Stelem_I2: case Code.Stelem_I4: case Code.Stelem_I8: case Code.Stelem_I:
                case Code.Stelem_R4: case Code.Stelem_R8: case Code.Stelem_Ref: case Code.Stelem:
                {
                    var v = f.Pop();
                    int i = f.Pop().Int;
                    switch (f.Pop().Obj)
                    {
                        case Array a: Conv.Store(a, i, v); break;
                        case EmuArray e: e.Items[i] = Narrow(v, e.Elem); break;
                        default: throw new EmuException("null array");
                    }
                    break;
                }
                case Code.Ldelema:
                {
                    int i = f.Pop().Int;
                    f.Push(Val.Ref(f.Pop().Obj switch
                    {
                        Array a => new ArraySlot(a, i),
                        EmuArray e => new ValSlot(e.Items, i),
                        _ => throw new EmuException("null array")
                    }));
                    break;
                }

                case Code.Ldind_I1: case Code.Ldind_U1: case Code.Ldind_I2: case Code.Ldind_U2: case Code.Ldind_I4: case Code.Ldind_U4:
                case Code.Ldind_I8: case Code.Ldind_I: case Code.Ldind_R4: case Code.Ldind_R8: case Code.Ldind_Ref:
                    f.Push(LoadInd(op, f.Pop()));
                    break;
                case Code.Stind_I1: case Code.Stind_I2: case Code.Stind_I4: case Code.Stind_I8: case Code.Stind_I:
                case Code.Stind_R4: case Code.Stind_R8: case Code.Stind_Ref:
                {
                    var v = f.Pop();
                    var to = f.Pop();
                    if (to.Kind == ValKind.Ref) ((Slot)to.Obj).Set(v);
                    else Mem.Write(to.Bits, op switch { Code.Stind_I1 => 1, Code.Stind_I2 => 2, Code.Stind_I4 => 4, _ => 8 }, v.Bits);
                    break;
                }
                case Code.Ldobj: f.Push(CopyVal(((Slot)f.Pop().Obj).Get())); break;
                case Code.Stobj:
                {
                    var v = f.Pop();
                    ((Slot)f.Pop().Obj).Set(CopyVal(v));
                    break;
                }
                case Code.Initobj:
                    ((Slot)f.Pop().Obj).Set(Default(Subst(((ITypeDefOrRef)ins.Operand).ToTypeSig(), f.TypeArgs, f.MethodArgs)));
                    break;

                case Code.Box: Box(f, (ITypeDefOrRef)ins.Operand); break;
                case Code.Unbox_Any:
                {
                    var v = f.Pop();
                    f.Push(v.Kind == ValKind.Obj && v.Obj is ValueType ? Conv.FromClr(v.Obj) : CopyVal(v));
                    break;
                }
                case Code.Unbox:
                {
                    var v = f.Pop();
                    f.Push(Val.Ref(new ValSlot([v.Obj is ValueType ? Conv.FromClr(v.Obj) : v], 0)));
                    break;
                }
                case Code.Castclass: break;
                case Code.Isinst:
                {
                    var v = f.Pop();
                    var want = Subst(((ITypeDefOrRef)ins.Operand).ToTypeSig(), f.TypeArgs, f.MethodArgs);
                    bool yes = v.Obj is EmuObject eo ? eo.Type == want.ToTypeDefOrRef().ResolveTypeDef() : BclBridge.Find(want)?.IsInstanceOfType(v.Obj) == true;
                    f.Push(yes ? v : Val.Null);
                    break;
                }

                case Code.Ldtoken:
                    f.Push(Val.Of(ins.Operand switch
                    {
                        IMethod mr when mr.IsMethod => new MethodToken { Method = mr },
                        IField fr when fr.IsField => new FieldToken { Field = fr.ResolveFieldDef() },
                        ITypeDefOrRef tr => new TypeToken { Sig = Subst(tr.ToTypeSig(), f.TypeArgs, f.MethodArgs) },
                        _ => throw new EmuException("ldtoken?")
                    }));
                    break;
                case Code.Ldftn: f.Push(Val.Of(new MethodPtr { Method = (IMethod)ins.Operand })); break;
                case Code.Ldvirtftn:
                    f.Pop();
                    f.Push(Val.Of(new MethodPtr { Method = (IMethod)ins.Operand }));
                    break;
                case Code.Sizeof:
                    f.Push(Val.I4(SizeOf(Subst(((ITypeDefOrRef)ins.Operand).ToTypeSig(), f.TypeArgs, f.MethodArgs))));
                    break;
                case Code.Localloc: f.Push(Val.Native(Mem.Map(new byte[Math.Clamp(f.Pop().Bits, 0, 1 << 20)]))); break;

                case Code.Throw: throw new EmuException("code threw");

                default:
                    if (op.ToString().StartsWith("Conv_"))
                    {
                        f.Push(Arith.Convert(op, f.Pop()));
                        break;
                    }
                    throw new EmuException("no clue how to run " + ins.OpCode);
            }
            ip = next;
        }
    }

    Val LoadInd(Code op, Val from)
    {
        if (from.Kind == ValKind.Ref) return CopyVal(((Slot)from.Obj).Get());
        return op switch
        {
            Code.Ldind_I1 => Val.I4((int)Mem.Read(from.Bits, 1, true)),
            Code.Ldind_U1 => Val.I4((int)Mem.Read(from.Bits, 1, false)),
            Code.Ldind_I2 => Val.I4((int)Mem.Read(from.Bits, 2, true)),
            Code.Ldind_U2 => Val.I4((int)Mem.Read(from.Bits, 2, false)),
            Code.Ldind_I4 or Code.Ldind_U4 => Val.I4((int)Mem.Read(from.Bits, 4, true)),
            Code.Ldind_I8 => Val.I8(Mem.Read(from.Bits, 8, true)),
            Code.Ldind_I => Val.Native(Mem.Read(from.Bits, 8, true)),
            _ => throw new EmuException("weird ldind")
        };
    }

    Val NewArray(TypeSig elem, long len)
    {
        if (len < 0 || len > 64_000_000) throw new EmuException("array too thicc");
        var clr = BclBridge.Find(elem);
        if (clr != null) return Val.Of(Array.CreateInstance(clr, (int)len));

        var td = elem.ToTypeDefOrRef()?.ScopeType?.ResolveTypeDef();
        if (td is { IsValueType: false } or null) return Val.Of(new object[len]);
        var arr = new EmuArray { Elem = elem, Items = new Val[len] };
        for (int i = 0; i < len; i++) arr.Items[i] = Default(elem);
        return Val.Of(arr);
    }

    void Box(Frame f, ITypeDefOrRef type)
    {
        var v = f.Pop();
        if (v.Kind == ValKind.Obj)
        {
            f.Push(v);
            return;
        }
        var clr = BclBridge.Find(Subst(type.ToTypeSig(), f.TypeArgs, f.MethodArgs));
        f.Push(Val.Of(clr == null ? Conv.ToClr(v, typeof(object)) : Conv.ToClr(v, clr)));
    }

    static int SizeOf(TypeSig s) => s.RemovePinnedAndModifiers().ElementType switch
    {
        ElementType.Boolean or ElementType.I1 or ElementType.U1 => 1,
        ElementType.Char or ElementType.I2 or ElementType.U2 => 2,
        ElementType.I4 or ElementType.U4 or ElementType.R4 => 4,
        ElementType.I8 or ElementType.U8 or ElementType.R8 => 8,
        _ => (int?)s.ToTypeDefOrRef()?.ResolveTypeDef()?.ClassSize is int n and > 0 ? n : throw new EmuException("sizeof?")
    };

    Val[] PopArgs(Frame f, int count)
    {
        var a = new Val[count];
        for (int i = count - 1; i >= 0; i--) a[i] = f.Pop();
        return a;
    }

    (IList<TypeSig> Ta, IList<TypeSig> Ma) GenericsOf(IMethod m, Frame f)
    {
        IList<TypeSig> ta = (m.DeclaringType?.ToTypeSig() as GenericInstSig)?.GenericArguments.Select(a => Subst(a, f.TypeArgs, f.MethodArgs)).ToList();
        IList<TypeSig> ma = (m as MethodSpec)?.GenericInstMethodSig?.GenericArguments.Select(a => Subst(a, f.TypeArgs, f.MethodArgs)).ToList();
        return (ta, ma);
    }

    void DoCall(Frame f, IMethod m, bool virt)
    {
        var sig = m.MethodSig;
        var args = PopArgs(f, sig.Params.Count + (sig.HasThis ? 1 : 0));

        if (args.Length > 0 && sig.HasThis && args[0].Obj is EmuDelegate del && m.Name == "Invoke")
        {
            var inner = del.Method.ResolveMethodDef();
            args = inner is { IsStatic: true } ? args[1..] : [del.Target, .. args[1..]];
            m = del.Method;
            sig = m.MethodSig;
            virt = false;
        }

        if (Fakes(m, args, out var fake))
        {
            if (sig.RetType.ElementType != ElementType.Void) f.Push(fake);
            return;
        }

        var (ta, ma) = GenericsOf(m, f);
        var def = (m as MethodDef) ?? (m as MethodSpec)?.Method as MethodDef ?? (m.DeclaringType?.Scope == null || m.DeclaringType.ScopeType is TypeDef ? m.ResolveMethodDef() : null);

        if (def != null && def.Module == module)
        {
            if (virt && def.IsVirtual && args[0].Kind == ValKind.Obj && args[0].Obj is EmuObject self) def = FindOverride(self.Type, def);
            if (!def.HasBody) throw new EmuException("native/abstract call " + def.Name);
            if (def.IsStatic || def.IsConstructor) EnsureInit(def.DeclaringType);
            for (int i = 0; i < sig.Params.Count; i++)
            {
                int a = i + (sig.HasThis ? 1 : 0);
                args[a] = Narrow(args[a], Subst(sig.Params[i], ta, ma));
            }
            var ret = Run(def, args, ta, ma);
            if (def.HasReturnType) f.Push(ret);
            return;
        }

        if (m.Name == ".ctor" && args[0].Obj is EmuObject) return;

        var result = CallBcl(m, args, ta, ma, false);
        if (sig.RetType.ElementType != ElementType.Void) f.Push(result);
    }

    static MethodDef FindOverride(TypeDef t, MethodDef m)
    {
        for (; t != null; t = t.BaseType?.ResolveTypeDef())
        {
            foreach (var x in t.Methods)
                if (x.IsVirtual && (x.Overrides.Any(o => o.MethodDeclaration.ResolveMethodDef() == m) || (x.Name == m.Name && new SigComparer().Equals(x.MethodSig, m.MethodSig))))
                    return x;
        }
        return m;
    }

    void DoNew(Frame f, IMethod ctor)
    {
        var args = PopArgs(f, ctor.MethodSig.Params.Count);
        var (ta, ma) = GenericsOf(ctor, f);
        var owner = ctor.DeclaringType.ScopeType?.ResolveTypeDef();

        if (args.Length == 2 && args[1].Obj is MethodPtr mp)
        {
            f.Push(Val.Of(new EmuDelegate { Target = args[0], Method = mp.Method }));
            return;
        }
        if (ctor.DeclaringType?.FullName == "System.Reflection.Emit.DynamicMethod")
        {
            var pt = (args.Length > 2 ? args[2].Obj as EmuArray : null)?.Items
                .Select(x => (x.Obj as TypeToken)?.Sig).ToArray() ?? [];
            f.Push(Val.Of(new FakeDynamicMethod
            {
                Name = args.Length > 0 ? args[0].Obj as string : "",
                RetType = args.Length > 1 ? (args[1].Obj as TypeToken)?.Sig : null,
                ParamTypes = pt
            }));
            return;
        }
        if (owner != null && owner.Module == module)
        {
            EnsureInit(owner);
            var o = Make(owner, ta);
            var self = owner.IsValueType ? Val.Ref(new ValSlot([Val.Of(o)], 0)) : Val.Of(o);
            Run(ctor.ResolveMethodDef(), [self, .. args], ta, ma);
            f.Push(owner.IsValueType ? ((Slot)self.Obj).Get() : self);
            return;
        }
        f.Push(CallBcl(ctor, args, ta, ma, true));
    }

    Val CallBcl(IMethod m, Val[] args, IList<TypeSig> ta, IList<TypeSig> ma, bool isNew)
    {
        var owner = BclBridge.Find(Subst(m.DeclaringType.ToTypeSig(), ta, ma)) ?? throw new EmuException("not allowed: " + m.FullName);
        var target = BclBridge.FindMethod(m, owner, s => Subst(s, ta, ma)) ?? throw new EmuException("cant find " + m.FullName);

        object self = null;
        int skip = 0;
        if (m.MethodSig.HasThis && !isNew)
        {
            skip = 1;
            var a0 = args[0];
            self = owner.IsValueType ? Conv.ToClr(a0, owner) : a0.Kind == ValKind.Ref ? ((Slot)a0.Obj).Get().Obj : a0.Obj ?? Conv.ToClr(a0, typeof(object));
            if (self == null) throw new EmuException("null this on " + m.Name);
        }

        var ps = target.GetParameters();
        var clrArgs = new object[ps.Length];
        for (int i = 0; i < ps.Length; i++) clrArgs[i] = Conv.ToClr(args[i + skip], ps[i].ParameterType);

        // someone passing 2gb to a ctor is not getting it
        if (isNew && clrArgs.Any(a => a is int n and > 64_000_000)) throw new EmuException("nah too big");

        object ret;
        try
        {
            ret = isNew ? ((ConstructorInfo)target).Invoke(clrArgs) : target.Invoke(self, clrArgs);
        }
        catch (TargetInvocationException ex)
        {
            throw new EmuException(m.Name + " blew up: " + ex.InnerException?.Message);
        }

        for (int i = 0; i < ps.Length; i++)
            if (ps[i].ParameterType.IsByRef && args[i + skip].Obj is Slot s) s.Set(Conv.FromClr(clrArgs[i]));
        if (skip == 1 && owner.IsValueType && args[0].Kind == ValKind.Ref) ((Slot)args[0].Obj).Set(Conv.FromClr(self));
        return Conv.FromClr(ret);
    }

    // runtime calls we answer ourselves
    bool Fakes(IMethod m, Val[] args, out Val ret)
    {
        ret = Val.Null;
        string type = m.DeclaringType?.FullName ?? "";
        string name = m.Name;

        switch (type)
        {
            case "System.Object" when name == ".ctor":
                return true;
            case "System.Object" when name == "Equals" && args.Length == 2 && args[0].Obj is FakeAssembly:
                ret = Val.I4(args[1].Obj is FakeAssembly ? 1 : 0);
                return true;
            case "System.String" when name is "Intern" or "IsInterned":
                ret = args[0];
                return true;
            case "System.Runtime.CompilerServices.RuntimeHelpers":
                if (name == "InitializeArray")
                {
                    FillArray(args[0].Obj, (args[1].Obj as FieldToken)?.Field?.InitialValue);
                    return true;
                }
                return name is "PrepareConstrainedRegions" or "RunClassConstructor" or "RunModuleConstructor";
            case "System.Threading.Monitor":
                if (name == "Enter" && args.Length == 2) ((Slot)args[1].Obj).Set(Val.I4(1));
                return true;
            case "System.GC":
                return name is "KeepAlive" or "SuppressFinalize" or "Collect";
            case "System.Type":
                return FakeType(name, args, ref ret);
            case "System.Reflection.Assembly":
                return FakeAsm(name, args, ref ret);
            case "System.Reflection.MemberInfo" or "System.Type" when name == "get_Module":
                ret = Val.Of(new FakeModule());
                return true;
            case "System.Reflection.Module" when name is "get_FullyQualifiedName" or "get_Name" or "get_ScopeName":
                ret = Val.Of("C:\\app\\" + module.Name);
                return true;
            case "System.Reflection.Module" when name == "GetTypes":
                ret = Val.Of(Array.Empty<object>());
                return true;
            case "System.Reflection.Module" when name == "ResolveSignature":
                ret = Val.Of((module as ModuleDefMD)?.ReadBlob((uint)args[1].Bits));
                return true;
            case "System.Reflection.Module" when name == "ResolveMethod":
                PayloadEntry = (uint)args[1].Bits;
                if (module is ModuleDefMD md && md.ResolveToken(PayloadEntry) is IMethod rm)
                {
                    ret = Val.Of(new MethodToken { Method = rm });
                    return true;
                }
                throw new EmuException("got what we came for");
            case "System.Runtime.InteropServices.GCHandle":
                if (name == "Alloc") ret = Val.Of(new FakeHandle { Target = args[0].Obj });
                else if (name == "get_Target") ret = Val.Of((((Slot)args[0].Obj).Get().Obj as FakeHandle)?.Target);
                else if (name == "AddrOfPinnedObject" && ((Slot)args[0].Obj).Get().Obj is FakeHandle fh)
                {
                    if (fh.Addr == 0 && fh.Target is byte[] pb) fh.Addr = Mem.Map(pb);
                    ret = Val.Native(fh.Addr);
                }
                return name is "Alloc" or "get_Target" or "Free" or "AddrOfPinnedObject";
            case "System.Reflection.Module" when name == "get_Assembly":
                ret = Val.Of(new FakeAssembly());
                return true;
            case "System.AppDomain" when name == "get_CurrentDomain":
                ret = Val.Of(new FakeDomain());
                return true;
            case "System.AppDomain" when name.StartsWith("add_") || name.StartsWith("remove_"):
                return true;
            case "System.AppDomain" when name == "Load":
                return FakeAsm("Load", args[1..], ref ret);
            case "System.Runtime.InteropServices.Marshal" when name == "GetHINSTANCE" && ImageBase != 0:
                ret = Val.Native(ImageBase);
                return true;
            case "System.Runtime.InteropServices.Marshal" when name == "Copy" && args.Length == 4:
                if (args[0].Obj is byte[] src) Mem.Copy(src, args[1].Int, args[2].Bits, args[3].Int);
                else if (args[1].Obj is byte[] dst) Mem.Copy(args[0].Bits, dst, args[2].Int, args[3].Int);
                else return false;
                return true;
            case "System.IntPtr" or "System.UIntPtr" when name.StartsWith("op_Explicit") || name.StartsWith("To"):
                ret = args[0].Kind == ValKind.Ref ? ((Slot)args[0].Obj).Get() : args[0];
                ret = m.MethodSig.RetType.ElementType switch
                {
                    ElementType.I4 or ElementType.U4 => Val.I4(ret.Int),
                    ElementType.I8 or ElementType.U8 => Val.I8(ret.Bits),
                    _ => Val.Native(ret.Bits)
                };
                return true;
            case "System.Array" when name == "CreateInstance" && args[0].Obj is TypeToken tt:
                ret = NewArray(tt.Sig, args[1].Bits);
                return true;
            case "System.Reflection.Emit.DynamicMethod":
                return FakeDynMethod(name, args, ref ret);
            case "System.Reflection.Emit.DynamicILInfo":
                return FakeDynInfo(name, args, ref ret);
            case "System.Reflection.Emit.ILGenerator":
                return FakeIlGen(name, args, ref ret);
            case "System.Reflection.MethodBase" when name == "GetMethodFromHandle":
                ret = args[0];
                return true;
            case "System.Reflection.MethodBase" when name == "Invoke" && args.Length >= 3 && args[0].Obj is MethodToken mtInv:
            {
                var defInv = mtInv.Method.ResolveMethodDef();
                if (defInv == null || !defInv.HasBody) return false;
                var invArgs = args[2].Obj is object[] oa ? oa.Select(Conv.FromClr).ToArray() : [];
                var fullArgs = defInv.IsStatic ? invArgs : [args[1], .. invArgs];
                ret = Run(defInv, fullArgs, null, (mtInv.Method as MethodSpec)?.GenericInstMethodSig?.GenericArguments);
                return true;
            }
            case "System.Delegate" when name == "CreateDelegate":
                if (args[^1].Obj is FakeDynamicMethod fdm) { ret = Val.Of(new FakeDynamicDelegate(fdm)); return true; }
                if (args[^1].Obj is MethodToken dmt) { ret = Val.Of(new EmuDelegate { Target = args.Length == 3 ? args[1] : Val.Null, Method = dmt.Method }); return true; }
                return false;
            case "System.Reflection.Emit.SignatureHelper":
                return FakeSigHelper(name, args, ref ret);
        }

        if (m.ResolveMethodDef() is { IsPinvokeImpl: true } pi && pi.ImplMap?.Name == "VirtualProtect")
        {
            (args[3].Obj as Slot)?.Set(Val.I4(0x20));
            ret = Val.I4(1);
            return true;
        }
        return false;
    }

    bool FakeType(string name, Val[] args, ref Val ret)
    {
        var tok = args.Length > 0 ? args[0].Obj as TypeToken : null;
        switch (name)
        {
            case "GetTypeFromHandle":
                ret = args[0];
                return true;
            case "GetElementType":
                ret = Val.Of(new TypeToken { Sig = tok.Sig.Next });
                return true;
            case "get_Assembly":
                ret = Val.Of(new FakeAssembly());
                return true;
            case "get_Module":
                ret = Val.Of(new FakeModule());
                return true;
            case "op_Equality" or "Equals" or "op_Inequality":
                bool same = new SigComparer().Equals(tok?.Sig, (args[1].Obj as TypeToken)?.Sig);
                ret = Val.I4(same ^ name == "op_Inequality" ? 1 : 0);
                return true;
            case "get_IsArray":
                ret = Val.I4(tok.Sig is SZArraySig ? 1 : 0);
                return true;
            case "get_TypeHandle":
                ret = args[0];
                return true;
            case "get_FullName":
                ret = Val.Of(tok?.Sig?.FullName);
                return true;
            case "get_Name":
                ret = Val.Of(tok?.Sig?.TypeName);
                return true;
        }
        return false;
    }

    static bool FakeDynMethod(string name, Val[] args, ref Val ret)
    {
        if (args[0].Obj is not FakeDynamicMethod dm) return false;
        switch (name)
        {
            case "GetDynamicILInfo":
                ret = Val.Of(new FakeDynamicILInfo(dm));
                return true;
            case "GetILGenerator":
                ret = Val.Of(new FakeILGenerator(dm));
                return true;
            case "CreateDelegate":
                ret = Val.Of(new FakeDynamicDelegate(dm));
                return true;
            case "get_Name":
                ret = Val.Of(dm.Name);
                return true;
            case "get_ReturnType":
                ret = Val.Of(new TypeToken { Sig = dm.RetType });
                return true;
        }
        return false;
    }

    static bool FakeDynInfo(string name, Val[] args, ref Val ret)
    {
        if (args[0].Obj is not FakeDynamicILInfo info) return false;
        var dm = info.Dm;
        switch (name)
        {
            case "GetTokenFor":
                object target = args[1].Obj switch
                {
                    MethodToken mt => mt.Method,
                    FieldToken ft => ft.Field,
                    TypeToken tt => tt.Sig.ToTypeDefOrRef(),
                    string s => s,
                    byte[] sig => sig,
                    _ => throw new EmuException("bad GetTokenFor arg")
                };
                int tbl = target switch
                {
                    IMethod => 0x0A,
                    IField => 0x04,
                    ITypeDefOrRef => 0x02,
                    string => 0x70,
                    _ => 0x11
                };
                ret = Val.I4(dm.AddToken(tbl, target));
                return true;
            case "SetCode":
                if (args[1].Obj is byte[] code) dm.Code = (byte[])code.Clone();
                return true;
            case "SetLocalSignature":
                if (args[1].Obj is byte[] lsig) dm.LocalSig = (byte[])lsig.Clone();
                return true;
            case "SetExceptions":
                if (args[1].Obj is byte[] ex) dm.Exceptions = (byte[])ex.Clone();
                return true;
        }
        return false;
    }

    static bool FakeIlGen(string name, Val[] args, ref Val ret)
    {
        if (args[0].Obj is not FakeILGenerator gen) return false;
        var dm = gen.Dm;
        switch (name)
        {
            case "DeclareLocal":
                var loc = new FakeLocal(dm.Locals.Count, (args[1].Obj as TypeToken)?.Sig);
                dm.Locals.Add(loc.Type);
                ret = Val.Of(loc);
                return true;
            case "DefineLabel":
                var lbl = new FakeLabel(dm.Labels.Count);
                dm.Labels.Add(lbl);
                ret = Val.Of(lbl);
                return true;
            case "MarkLabel":
                if (args[1].Obj is FakeLabel mk) mk.Offset = dm.Emitted.Count;
                return true;
            case "Emit" when args.Length >= 2 && args[1].Obj is System.Reflection.Emit.OpCode rOp:
                var dOp = ToDnlibOpCode(rOp);
                object arg = args.Length > 2 ? args[2].Obj switch
                {
                    MethodToken mt => mt.Method,
                    FieldToken ft => ft.Field,
                    TypeToken tt => tt.Sig.ToTypeDefOrRef(),
                    FakeLocal fl => fl,
                    FakeLabel flb => flb,
                    string s => s,
                    _ => args[2].Kind == ValKind.Float ? args[2].Dbl : (object)args[2].Bits
                } : null;
                dm.Emitted.Add((dOp, arg));
                return true;
        }
        return false;
    }

    bool FakeSigHelper(string name, Val[] args, ref Val ret)
    {
        switch (name)
        {
            case "GetLocalVarSigHelper":
                ret = Val.Of(new FakeSignatureHelper());
                return true;
            case "AddArgument" when args[0].Obj is FakeSignatureHelper sh:
                sh.Args.Add((args[1].Obj as TypeToken)?.Sig);
                return true;
            case "GetSignature" when args[0].Obj is FakeSignatureHelper sh:
                ret = Val.Of(sh.BuildLocalSig(module));
                return true;
        }
        return false;
    }

    static dnlib.DotNet.Emit.OpCode ToDnlibOpCode(System.Reflection.Emit.OpCode op)
    {
        ushort v = (ushort)op.Value;
        return (v & 0xFF00) == 0xFE00 ? OpCodes.TwoByteOpCodes[v & 0xFF] : OpCodes.OneByteOpCodes[v & 0xFF];
    }

    bool FakeAsm(string name, Val[] args, ref Val ret)
    {
        switch (name)
        {
            case "GetExecutingAssembly" or "GetCallingAssembly" or "GetEntryAssembly" or "GetAssembly":
                ret = Val.Of(new FakeAssembly());
                return true;
            case "op_Equality" or "Equals":
                ret = Val.I4(1);
                return true;
            case "op_Inequality":
                ret = Val.I4(0);
                return true;
            case "get_ManifestModule":
                ret = Val.Of(new FakeModule());
                return true;
            case "Load" when args[0].Obj is byte[] raw:
                LoadedAssemblies.Add((byte[])raw.Clone()); // they love wiping the buffer after
                ret = Val.Of(new FakeAssembly { Raw = raw });
                return true;
            case "LoadModule" when args[^1].Obj is byte[] mod:
                LoadedAssemblies.Add((byte[])mod.Clone());
                ret = Val.Of(new FakeModule());
                return true;
            case "GetManifestResourceStream" when args[^1].Obj is string res:
                var er = module.Resources.FindEmbeddedResource(res);
                ret = er == null ? Val.Null : Val.Of(new MemoryStream(er.CreateReader().ToArray()));
                return true;
        }
        return false;
    }

    static void FillArray(object arr, byte[] data)
    {
        if (arr is not Array a || data == null) throw new EmuException("bad array init");
        Buffer.BlockCopy(data, 0, a, 0, Math.Min(data.Length, Buffer.ByteLength(a)));
    }
}
