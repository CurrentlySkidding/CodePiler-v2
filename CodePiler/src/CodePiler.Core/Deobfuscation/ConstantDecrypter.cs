using CodePiler.Core.Emulation;
using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace CodePiler.Core.Deobfuscation;

class ConstantDecrypter
{
    readonly ModuleDefMD module;
    readonly bool dirty;
    readonly Emulator emu;
    readonly CancellationToken token;
    readonly Dictionary<MethodDef, bool> verdicts = new();
    readonly HashSet<MethodDef> hopeless = new();
    int blobs;

    public HashSet<MethodDef> Used { get; } = new();
    public int Count { get; private set; }
    public List<string> Fails { get; } = new();

    public ConstantDecrypter(ModuleDefMD m, bool dirty, Emulator emu, CancellationToken token)
    {
        module = m;
        this.dirty = dirty;
        this.emu = emu;
        this.token = token;
    }

    public void Run()
    {
        foreach (var t in module.GetTypes().ToList())
            foreach (var m in t.Methods)
            {
                token.ThrowIfCancellationRequested();
                if (m.Body != null) Patch(m);
            }
    }

    void Patch(MethodDef m)
    {
        var il = m.Body.Instructions;
        HashSet<Instruction> targets = null;

        for (int i = 0; i < il.Count; i++)
        {
            if (il[i].OpCode.Code != Code.Call || il[i].Operand is not IMethod callee) continue;
            var def = callee as MethodDef ?? (callee as MethodSpec)?.Method as MethodDef;
            if (def == null || def == m || hopeless.Contains(def) || !LooksLikeDecrypter(def)) continue;

            targets ??= Folder.Targets(m);
            int n = def.MethodSig.Params.Count;
            var args = new object[n];
            var spots = new int[n];
            bool ok = true;
            int at = i;
            for (int a = n - 1; a >= 0 && ok; a--)
            {
                if (targets.Contains(il[at])) { ok = false; break; }
                at--;
                while (at >= 0 && il[at].OpCode.Code == Code.Nop) at--;
                ok = at >= 0 && Literal(il[at], out args[a]);
                spots[a] = at;
            }
            if (!ok) continue;

            var ma = (callee as MethodSpec)?.GenericInstMethodSig.GenericArguments;
            object val;
            try { val = emu.Call(def, ma, args); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Fails.Add(ex.Message);
                if (!Used.Contains(def) && Fails.Count(f => f == ex.Message) > 20) hopeless.Add(def);
                continue;
            }

            var made = Emit(val);
            if (made == null) continue;
            foreach (int s in spots) Nop(il[s]);
            il[i].OpCode = made[0].OpCode;
            il[i].Operand = made[0].Operand;
            for (int k = 1; k < made.Count; k++) il.Insert(i + k, made[k]);
            i += made.Count - 1;
            Used.Add(def);
            Count++;
        }
    }

    static void Nop(Instruction i)
    {
        i.OpCode = OpCodes.Nop;
        i.Operand = null;
    }

    static bool Literal(Instruction i, out object v)
    {
        v = null;
        if (i.IsLdcI4()) v = i.GetLdcI4Value();
        else if (i.OpCode.Code is Code.Ldstr or Code.Ldc_I8 or Code.Ldc_R4 or Code.Ldc_R8) v = i.Operand is UTF8String u ? u.String : i.Operand;
        else return i.OpCode.Code == Code.Ldnull;
        return true;
    }

    List<Instruction> Emit(object v)
    {
        switch (v)
        {
            case string s: return [OpCodes.Ldstr.ToInstruction(s)];
            case int i: return [OpCodes.Ldc_I4.ToInstruction(i)];
            case uint i: return [OpCodes.Ldc_I4.ToInstruction((int)i)];
            case bool b: return [OpCodes.Ldc_I4.ToInstruction(b ? 1 : 0)];
            case byte or sbyte or short or ushort: return [OpCodes.Ldc_I4.ToInstruction(Convert.ToInt32(v))];
            case char c: return [OpCodes.Ldc_I4.ToInstruction((int)c)];
            case long l: return [OpCodes.Ldc_I8.ToInstruction(l)];
            case ulong l: return [OpCodes.Ldc_I8.ToInstruction((long)l)];
            case float f: return [OpCodes.Ldc_R4.ToInstruction(f)];
            case double d: return [OpCodes.Ldc_R8.ToInstruction(d)];
            case Array arr when arr.Rank == 1 && arr.GetType().GetElementType().IsPrimitive: return EmitArray(arr);
            default: return null;
        }
    }

    // same shape the c# compiler spits out for new byte[] { ... }
    List<Instruction> EmitArray(Array arr)
    {
        var elem = module.CorLibTypes.GetCorLibTypeSig("System", arr.GetType().GetElementType().Name, module.CorLibTypes.AssemblyRef);
        var made = new List<Instruction> { OpCodes.Ldc_I4.ToInstruction(arr.Length), OpCodes.Newarr.ToInstruction(elem.ToTypeDefOrRef()) };
        if (arr.Length == 0) return made;

        var raw = new byte[Buffer.ByteLength(arr)];
        Buffer.BlockCopy(arr, 0, raw, 0, raw.Length);

        var holder = module.Find("<PrivateImplementationDetails>", true);
        if (holder == null)
        {
            holder = new TypeDefUser("<PrivateImplementationDetails>", module.CorLibTypes.Object.TypeDefOrRef) { Attributes = TypeAttributes.Sealed };
            module.Types.Add(holder);
        }
        string boxName = "__StaticArrayInitTypeSize=" + raw.Length;
        var box = holder.NestedTypes.FirstOrDefault(t => t.Name == boxName);
        if (box == null)
        {
            box = new TypeDefUser(boxName, module.CorLibTypes.GetTypeRef("System", "ValueType"))
            {
                Attributes = TypeAttributes.NestedPrivate | TypeAttributes.ExplicitLayout | TypeAttributes.Sealed,
                ClassLayout = new ClassLayoutUser(1, (uint)raw.Length)
            };
            holder.NestedTypes.Add(box);
        }
        var fld = new FieldDefUser("$data" + blobs++, new FieldSig(box.ToTypeSig()), FieldAttributes.Assembly | FieldAttributes.Static | FieldAttributes.InitOnly | FieldAttributes.HasFieldRVA) { InitialValue = raw };
        holder.Fields.Add(fld);

        var helpers = module.CorLibTypes.GetTypeRef("System.Runtime.CompilerServices", "RuntimeHelpers");
        var sig = MethodSig.CreateStatic(module.CorLibTypes.Void,
            new ClassSig(module.CorLibTypes.GetTypeRef("System", "Array")), new ValueTypeSig(module.CorLibTypes.GetTypeRef("System", "RuntimeFieldHandle")));
        made.Add(OpCodes.Dup.ToInstruction());
        made.Add(OpCodes.Ldtoken.ToInstruction(fld));
        made.Add(OpCodes.Call.ToInstruction(new MemberRefUser(module, "InitializeArray", sig, helpers)));
        return made;
    }

    bool LooksLikeDecrypter(MethodDef m)
    {
        if (verdicts.TryGetValue(m, out var v)) return v;
        return verdicts[m] = Judge(m);
    }

    bool Judge(MethodDef m)
    {
        if (!m.IsStatic || !m.HasBody || m.IsConstructor || m.MethodSig.Params.Count > 6) return false;
        var ret = m.ReturnType.RemovePinnedAndModifiers();
        bool generic = ret is GenericMVar;
        if (!generic && ret.ElementType is not (ElementType.String or ElementType.I4 or ElementType.I8 or ElementType.R4 or ElementType.R8)
            && !(dirty && ret.ElementType == ElementType.Object)) return false;
        foreach (var p in m.MethodSig.Params)
            if (p.RemovePinnedAndModifiers().ElementType is not (>= ElementType.Boolean and <= ElementType.String)) return false;

        // follow helpers a bit, decrypters love splitting themselves up
        bool xor = false, builds = false, b64 = false, outside = false;
        var seen = new HashSet<MethodDef>();
        var q = new Queue<(MethodDef M, int D)>();
        q.Enqueue((m, 0));
        var home = m.DeclaringType.FindStaticConstructor();
        if (home != null && !m.DeclaringType.IsGlobalModuleType) q.Enqueue((home, 2));

        while (q.Count > 0)
        {
            var (x, d) = q.Dequeue();
            if (!seen.Add(x) || x.Body == null) continue;
            foreach (var i in x.Body.Instructions)
            {
                if (i.OpCode.Code == Code.Xor) xor = true;
                if (i.Operand is not IMethod { DeclaringType: { } owner } call) continue;
                string type = owner.FullName, name = call.Name;
                if (type == "System.Text.Encoding" && name == "GetString" || type == "System.String" && name is ".ctor" or "Intern" || type == "System.Text.StringBuilder" && name == "ToString") builds = true;
                if (type == "System.Convert" && name == "FromBase64String" || type.StartsWith("System.Security.Cryptography.")) b64 = true;
                if (type == "System.Buffer" && name == "BlockCopy" && generic) builds = true;
                if (type.StartsWith("System.IO.File") || type.StartsWith("System.Net") || type.StartsWith("System.Diagnostics.Process") || type == "System.Environment" || type == "System.DateTime" || type == "System.Console") outside = true;
                var def = call as MethodDef ?? (call as MethodSpec)?.Method as MethodDef;
                if (def != null && d < 3) q.Enqueue((def, d + 1));
            }
        }
        if (outside) return false;
        if (generic) return dirty && m.MethodSig.Params.Count is 1 or 2 && builds;
        if (ret.ElementType != ElementType.String) return dirty && xor && m.DeclaringType.IsGlobalModuleType;
        if (m.MethodSig.Params.Count == 0) return dirty && xor && builds;
        return builds && (xor || b64) || dirty && b64;
    }
}
