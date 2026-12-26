using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace CodePiler.Core.Deobfuscation;

static class ProxyInliner
{
    public static int Run(ModuleDefMD m, bool shortNames)
    {
        var proxies = new Dictionary<MethodDef, Instruction>();
        foreach (var t in m.GetTypes())
            foreach (var x in t.Methods)
                if (Peek(x, shortNames) is { } real) proxies[x] = real;
        if (proxies.Count == 0) return 0;

        int n = 0;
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

    static Instruction Peek(MethodDef m, bool shortNames)
    {
        if (m.Body == null || !m.IsStatic || m.IsConstructor || m.IsPublic && !m.DeclaringType.IsNotPublic || m.Body.HasExceptionHandlers || m.HasGenericParameters) return null;
        if (!NameCheck.IsBad(m.Name, shortNames)) return null;

        var il = m.Body.Instructions.Where(i => i.OpCode.Code != Code.Nop).ToList();
        int n = m.MethodSig.Params.Count;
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
