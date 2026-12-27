using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace CodePiler.Core.Deobfuscation;

static class JunkRemover
{
    public static int Run(ModuleDefMD m, ICollection<MethodDef> decrypters)
    {
        int n = 0;
        n += StripMarkers(m);
        n += DropEmbedded(m);
        foreach (var x in m.GetTypes().SelectMany(t => t.Methods)) x.IsNoInlining = false;

        // module cctor is where all the anti-whatever gets kicked off
        var cctor = m.GlobalType.FindStaticConstructor();
        if (cctor?.Body != null)
        {
            foreach (var i in cctor.Body.Instructions)
                if (i.OpCode.Code == Code.Call && i.Operand is MethodDef d && d.DeclaringType == m.GlobalType && d.MethodSig.Params.Count == 0 && !d.HasReturnType)
                {
                    i.OpCode = OpCodes.Nop;
                    i.Operand = null;
                    n++;
                }
            if (cctor.Body.Instructions.All(i => i.OpCode.Code is Code.Nop or Code.Ret)) m.GlobalType.Methods.Remove(cctor);
        }
        n += KillAntiDebug(m);
        n += StripDeadHandlers(m);

        var suspects = decrypters.Select(d => d.DeclaringType).Append(m.GlobalType).ToHashSet();
        for (int round = 0; round < 10; round++)
        {
            int before = n;
            var used = Refs.Methods(m);
            foreach (var d in decrypters)
                if (d.DeclaringType != null && !used.Contains(d))
                {
                    d.DeclaringType.Methods.Remove(d);
                    n++;
                }
            foreach (var x in m.GlobalType.Methods.ToList())
                if (!used.Contains(x) && !x.IsConstructor)
                {
                    m.GlobalType.Methods.Remove(x);
                    n++;
                }

            var types = Refs.Types(m);
            foreach (var t in suspects.Where(t => !t.IsGlobalModuleType && !types.Contains(t)).ToList())
            {
                // dont nuke a real class just cause it had a decrypt helper in it
                if (t.Methods.Any(x => used.Contains(x) || !x.IsConstructor && !x.IsPrivate && !decrypters.Contains(x) && x.IsPublic && !t.Name.String.StartsWith("<"))) continue;
                if (t.DeclaringType != null) t.DeclaringType.NestedTypes.Remove(t);
                else m.Types.Remove(t);
                suspects.Remove(t);
                n++;
            }
            foreach (var t in m.GlobalType.NestedTypes.Where(t => !types.Contains(t)).ToList())
            {
                m.GlobalType.NestedTypes.Remove(t);
                n++;
            }
            var fields = UsedFields(m);
            foreach (var f in m.GlobalType.Fields.Where(f => !fields.Contains(f)).ToList())
            {
                m.GlobalType.Fields.Remove(f);
                n++;
            }
            if (n == before) break;
        }
        return n + WipeModule(m);
    }

    // nothing real lives in <Module>, so once nobody points at it the whole thing can go
    static int WipeModule(ModuleDefMD m)
    {
        var g = m.GlobalType;
        bool InModule(ITypeDefOrRef t)
        {
            for (var d = t?.ScopeType as TypeDef; d != null; d = d.DeclaringType)
                if (d == g) return true;
            return false;
        }
        bool Touches(object o) => o switch
        {
            ITypeDefOrRef t => InModule(t),
            IMemberRef r => InModule(r.DeclaringType),
            _ => false
        };

        foreach (var t in m.Types.Where(t => t != g).SelectMany(t => t.NestedTypes.Prepend(t)))
            foreach (var x in t.Methods.Where(x => x.Body != null))
                if (x.Body.Instructions.Any(i => Touches(i.Operand)) || x.Body.Variables.Any(v => InModule(v.Type.ToTypeDefOrRef()))) return 0;

        // a real [ModuleInitializer] calls out into a normal class, leave that alone
        var cctor = g.FindStaticConstructor();
        if (cctor?.Body?.Instructions.Any(i => i.Operand is IMethod { DeclaringType: { ScopeType: TypeDef } d } && !InModule(d)) == true) return 0;

        int n = g.Methods.Count + g.Fields.Count + g.NestedTypes.Count;
        g.Methods.Clear();
        g.Fields.Clear();
        g.NestedTypes.Clear();
        return n;
    }

    static int StripMarkers(ModuleDefMD m)
    {
        int n = 0;
        foreach (var h in new IHasCustomAttribute[] { m, m.Assembly }.Concat(m.GetTypes()))
        {
            if (h == null) continue;
            foreach (var ca in h.CustomAttributes.ToList())
                if (ObfuscatorDetector.IsMarker(ca.TypeFullName) || ca.TypeFullName is "System.Runtime.CompilerServices.SuppressIldasmAttribute" or "System.Reflection.ObfuscateAssemblyAttribute" or "System.Reflection.ObfuscationAttribute")
                {
                    h.CustomAttributes.Remove(ca);
                    n++;
                }
        }
        var used = Refs.Types(m);
        foreach (var t in m.Types.Where(t => ObfuscatorDetector.IsMarker(t.FullName) && !used.Contains(t)).ToList())
        {
            m.Types.Remove(t);
            n++;
        }
        return n;
    }

    // the compiler bakes its own little attribute classes in (Embedded, RefSafetyRules, Nullable...). itll do that again on rebuild
    static int DropEmbedded(ModuleDefMD m)
    {
        var dead = m.Types.Where(t => t.BaseType?.FullName == "System.Attribute"
            && t.CustomAttributes.Any(c => c.TypeFullName == "System.Runtime.CompilerServices.CompilerGeneratedAttribute")
            && t.CustomAttributes.Any(c => c.AttributeType?.ScopeType is TypeDef)).ToHashSet();
        if (dead.Count == 0) return 0;

        void Strip(IHasCustomAttribute h)
        {
            if (h == null) return;
            foreach (var ca in h.CustomAttributes.ToList())
                if (ca.AttributeType?.ScopeType is TypeDef d && dead.Contains(d)) h.CustomAttributes.Remove(ca);
        }
        Strip(m);
        Strip(m.Assembly);
        foreach (var t in m.GetTypes())
        {
            Strip(t);
            foreach (var g in t.GenericParameters) Strip(g);
            foreach (var f in t.Fields) Strip(f);
            foreach (var p in t.Properties) Strip(p);
            foreach (var e in t.Events) Strip(e);
            foreach (var x in t.Methods)
            {
                Strip(x);
                foreach (var g in x.GenericParameters) Strip(g);
                foreach (var p in x.ParamDefs) Strip(p);
            }
        }
        var used = Refs.Types(m);
        int n = 0;
        foreach (var t in dead.Where(t => !used.Contains(t)))
        {
            m.Types.Remove(t);
            n++;
        }
        return n;
    }

    // tiny void methods that check for a debugger then bail out
    static int KillAntiDebug(ModuleDefMD m)
    {
        var bad = new HashSet<MethodDef>();
        foreach (var t in m.GetTypes())
            foreach (var x in t.Methods)
            {
                if (x.Body == null || !x.IsStatic || x.HasReturnType || x.MethodSig.Params.Count > 1 || !NameCheck.IsBad(x.Name, true)) continue;
                var calls = x.Body.Instructions.Select(i => i.Operand as IMethod).Where(c => c != null).Select(c => c.DeclaringType?.FullName + "." + c.Name).ToHashSet();
                bool looks = calls.Any(c => c is "System.Diagnostics.Debugger.get_IsAttached" or "System.Diagnostics.Debugger.IsLogging" || c.EndsWith(".IsDebuggerPresent") || c.EndsWith(".CheckRemoteDebuggerPresent"));
                bool bails = calls.Any(c => c is "System.Environment.FailFast" or "System.Environment.Exit" or "System.Diagnostics.Process.Kill");
                if (looks && bails) bad.Add(x);
            }
        int n = 0;

        // Neutralize inline Debugger.IsAttached / IsLogging / FailFast checks in <Module>..cctor
        var modCctor = m.GlobalType.FindStaticConstructor();
        if (modCctor?.Body != null)
        {
            var il = modCctor.Body.Instructions;
            for (int i = 0; i < il.Count; i++)
            {
                if (il[i].OpCode.Code != Code.Call || il[i].Operand is not IMethod cm) continue;
                string full = cm.DeclaringType?.FullName + "." + cm.Name;
                if (full is "System.Diagnostics.Debugger.get_IsAttached" or "System.Diagnostics.Debugger.IsLogging")
                {
                    il[i].OpCode = OpCodes.Ldc_I4_0;
                    il[i].Operand = null;
                    n++;
                }
                else if (full == "System.Environment.FailFast")
                {
                    il[i].OpCode = OpCodes.Pop;
                    il[i].Operand = null;
                    n++;
                }
            }
        }

        foreach (var t in m.GetTypes())
            foreach (var x in t.Methods.Where(x => x.Body != null && !bad.Contains(x)))
                foreach (var i in x.Body.Instructions)
                    if (i.OpCode.Code == Code.Call && i.Operand is MethodDef d && bad.Contains(d))
                    {
                        i.OpCode = d.MethodSig.Params.Count == 0 ? OpCodes.Nop : OpCodes.Pop;
                        i.Operand = null;
                        n++;
                    }
        var refs = Refs.Methods(m);
        foreach (var b in bad.Where(b => !refs.Contains(b))) b.DeclaringType.Methods.Remove(b);
        return n;
    }

    static HashSet<FieldDef> UsedFields(ModuleDef m)
    {
        var r = new HashSet<FieldDef>();
        foreach (var t in m.GetTypes())
            foreach (var x in t.Methods.Where(x => x.Body != null))
                foreach (var i in x.Body.Instructions)
                    if (i.Operand is FieldDef f) r.Add(f);
        return r;
    }

    static int StripDeadHandlers(ModuleDefMD m)
    {
        int n = 0;
        foreach (var t in m.GetTypes())
            foreach (var x in t.Methods)
            {
                if (x.Body == null || x.Body.ExceptionHandlers.Count == 0) continue;
                var il = x.Body.Instructions;
                foreach (var eh in x.Body.ExceptionHandlers.ToList())
                {
                    int hs = il.IndexOf(eh.HandlerStart);
                    int he = eh.HandlerEnd == null ? il.Count : il.IndexOf(eh.HandlerEnd);
                    if (hs < 0 || he <= hs) { x.Body.ExceptionHandlers.Remove(eh); n++; continue; }
                    bool noop = true;
                    for (int i = hs; i < he; i++)
                        if (il[i].OpCode.Code is not (Code.Nop or Code.Endfinally or Code.Endfilter)) { noop = false; break; }
                    if (noop && eh.HandlerType is ExceptionHandlerType.Fault or ExceptionHandlerType.Finally)
                    {
                        x.Body.ExceptionHandlers.Remove(eh);
                        n++;
                    }
                }
            }
        return n;
    }
}
