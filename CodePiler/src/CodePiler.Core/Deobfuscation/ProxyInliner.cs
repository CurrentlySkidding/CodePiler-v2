using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace CodePiler.Core.Deobfuscation;

static class ProxyInliner
{
    public static int Run(ModuleDefMD m, bool shortNames)
    {
        int n = 0;

        // 1. Collect static function-pointer & delegate-field proxies initialized in .cctor
        var ptrTargets = new Dictionary<FieldDef, IMethod>();
        var fieldTargets = new Dictionary<FieldDef, IMethod>();
        foreach (var t in m.GetTypes())
        {
            var cctor = t.FindStaticConstructor();
            if (cctor?.Body == null) continue;
            var il = cctor.Body.Instructions;
            for (int i = 0; i < il.Count; i++)
            {
                if (i + 1 < il.Count &&
                    il[i].OpCode.Code == Code.Ldftn && il[i].Operand is IMethod pTarget &&
                    il[i + 1].OpCode.Code == Code.Stsfld && il[i + 1].Operand is FieldDef pFd)
                {
                    ptrTargets[pFd] = pTarget;
                }
                if (i + 3 < il.Count &&
                    il[i].OpCode.Code == Code.Ldnull &&
                    il[i + 1].OpCode.Code == Code.Ldftn && il[i + 1].Operand is IMethod dTarget &&
                    il[i + 2].OpCode.Code == Code.Newobj &&
                    il[i + 3].OpCode.Code == Code.Stsfld && il[i + 3].Operand is FieldDef dFd)
                {
                    fieldTargets[dFd] = dTarget;
                }
            }
        }

        // 2. Collapse `ldftn target; calli sig` and `ldsfld ptrField; calli sig` -> `call target`
        foreach (var t in m.GetTypes())
            foreach (var x in t.Methods)
            {
                if (x.Body == null) continue;
                var il = x.Body.Instructions;
                var targets = Folder.Targets(x);
                for (int i = 0; i + 1 < il.Count; i++)
                {
                    IMethod target = null;
                    if (il[i].OpCode.Code == Code.Ldftn && il[i].Operand is IMethod mTarget) target = mTarget;
                    else if (il[i].OpCode.Code == Code.Ldsfld && il[i].Operand is IField fRef &&
                        fRef.ResolveFieldDef() is { } fd && ptrTargets.TryGetValue(fd, out var fTarget)) target = fTarget;
                    if (target == null) continue;

                    int next = i + 1;
                    while (next < il.Count && il[next].OpCode.Code == Code.Nop && !targets.Contains(il[next])) next++;
                    if (next >= il.Count || targets.Contains(il[next]) || il[next].OpCode.Code != Code.Calli) continue;

                    il[i].OpCode = OpCodes.Nop;
                    il[i].Operand = null;
                    il[next].OpCode = OpCodes.Call;
                    il[next].Operand = target;
                    n++;
                }
            }

        // 3. Collect proxy methods (both direct call proxies and delegate-field wrapper proxies)
        var proxies = new Dictionary<MethodDef, Instruction>();
        foreach (var t in m.GetTypes())
            foreach (var x in t.Methods)
                if (Peek(x, shortNames, fieldTargets) is { } real) proxies[x] = real;
        if (proxies.Count == 0) return n;

        foreach (var t in m.GetTypes())
            foreach (var x in t.Methods)
            {
                if (x.Body == null) continue;
                foreach (var i in x.Body.Instructions)
                {
                    // proxies calling proxies is a thing, ugh
                    for (int hop = 0; hop < 10 && i.OpCode.Code == Code.Call && i.Operand is MethodDef d && d != x && proxies.TryGetValue(d, out var real); hop++)
                    {
                        i.OpCode = real.OpCode;
                        i.Operand = real.Operand;
                        n++;
                    }
                }
            }

        var refs = Refs.Methods(m);
        foreach (var p in proxies.Keys)
            if (!refs.Contains(p)) p.DeclaringType.Methods.Remove(p);
        return n;
    }

    static Instruction Peek(MethodDef m, bool shortNames, Dictionary<FieldDef, IMethod> fieldTargets)
    {
        if (m.Body == null || !m.IsStatic || m.IsConstructor || m.IsPublic && !m.DeclaringType.IsNotPublic || m.Body.HasExceptionHandlers || m.HasGenericParameters) return null;

        var il = m.Body.Instructions.Where(i => i.OpCode.Code != Code.Nop).ToList();
        int n = m.MethodSig.Params.Count;

        // Delegate-field wrapper: ldsfld field; ldarg.0..n-1; callvirt Invoke; ret
        if (il.Count == n + 3 && il[^1].OpCode.Code == Code.Ret &&
            il[0].OpCode.Code == Code.Ldsfld && il[0].Operand is FieldDef fd && fieldTargets.TryGetValue(fd, out var delTarget) &&
            il[n + 1].OpCode.Code == Code.Callvirt && (il[n + 1].Operand as IMethod)?.Name == "Invoke")
        {
            bool argsOk = true;
            for (int i = 0; i < n && argsOk; i++)
                argsOk = il[i + 1].IsLdarg() && il[i + 1].GetParameterIndex() == i;
            if (argsOk) return OpCodes.Call.ToInstruction(delTarget);
        }

        if (!NameCheck.IsBad(m.Name, shortNames) && !m.DeclaringType.Name.String.StartsWith("<>", StringComparison.Ordinal)) return null;

        if (il.Count != n + 2 || il[^1].OpCode.Code != Code.Ret) return null;
        for (int i = 0; i < n; i++)
            if (!il[i].IsLdarg() || il[i].GetParameterIndex() != i) return null;

        var call = il[n];
        if (call.OpCode.Code is not (Code.Call or Code.Callvirt or Code.Newobj) || call.Operand is not IMethod target || target == m) return null;
        int need = target.MethodSig.Params.Count + (call.OpCode.Code != Code.Newobj && target.MethodSig.HasThis ? 1 : 0);
        return need == n ? call : null;
    }
}

static class Refs
{
    public static HashSet<MethodDef> Methods(ModuleDef m)
    {
        var r = new HashSet<MethodDef>();
        foreach (var t in m.GetTypes())
        {
            foreach (var x in t.Methods)
            {
                foreach (var o in x.Overrides) Add(o.MethodDeclaration);
                if (x.Body == null) continue;
                foreach (var i in x.Body.Instructions) if (i.Operand is IMethod im && im.IsMethod && !(i.Operand is MethodDef self && self == x)) Add(im);
            }
        }
        if (m.EntryPoint != null) r.Add(m.EntryPoint);
        return r;

        void Add(IMethod im)
        {
            var d = im as MethodDef ?? (im as MethodSpec)?.Method as MethodDef ?? (im.DeclaringType?.ScopeType is TypeDef ? im.ResolveMethodDef() : null);
            if (d != null) r.Add(d);
        }
    }

    // types mentioned anywhere outside of themselves
    public static HashSet<TypeDef> Types(ModuleDef m)
    {
        var r = new HashSet<TypeDef>();
        foreach (var t in m.GetTypes())
        {
            void Hit(TypeDef d)
            {
                for (; d != null; d = d.DeclaringType)
                    if (d != t && !Inside(t, d)) r.Add(d);
            }
            void Sig(TypeSig s)
            {
                for (; s != null; s = s.Next)
                {
                    if (s is GenericInstSig g)
                    {
                        Hit(g.GenericType?.TypeDefOrRef?.ResolveTypeDef());
                        foreach (var a in g.GenericArguments) Sig(a);
                    }
                    else if (s is TypeDefOrRefSig { TypeDef: { } d }) Hit(d);
                }
            }
            void Ref(ITypeDefOrRef x) { if (x != null) Sig(x.ToTypeSig()); }
            void Attrs(IHasCustomAttribute h)
            {
                foreach (var ca in h.CustomAttributes)
                {
                    if (!ObfuscatorDetector.IsMarker(ca.TypeFullName)) Ref(ca.AttributeType);
                    foreach (var a in ca.ConstructorArguments) if (a.Value is TypeSig ts) Sig(ts);
                }
            }

            Ref(t.BaseType);
            Attrs(t);
            foreach (var i in t.Interfaces) Ref(i.Interface);
            foreach (var f in t.Fields) { Sig(f.FieldType); Attrs(f); }
            foreach (var p in t.Properties) Attrs(p);
            foreach (var x in t.Methods)
            {
                Attrs(x);
                Sig(x.MethodSig.RetType);
                foreach (var p in x.MethodSig.Params) Sig(p);
                if (x.Body == null) continue;
                foreach (var l in x.Body.Variables) Sig(l.Type);
                foreach (var eh in x.Body.ExceptionHandlers) Ref(eh.CatchType);
                foreach (var i in x.Body.Instructions)
                {
                    switch (i.Operand)
                    {
                        case ITypeDefOrRef tr: Ref(tr); break;
                        case MethodSpec ms:
                            Ref(ms.DeclaringType);
                            foreach (var a in ms.GenericInstMethodSig.GenericArguments) Sig(a);
                            break;
                        case IMemberRef mr: Ref(mr.DeclaringType); break;
                    }
                }
            }
        }
        return r;
    }

    static bool Inside(TypeDef t, TypeDef maybeParent)
    {
        for (var p = t; p != null; p = p.DeclaringType)
            if (p == maybeParent) return true;
        return false;
    }
}
