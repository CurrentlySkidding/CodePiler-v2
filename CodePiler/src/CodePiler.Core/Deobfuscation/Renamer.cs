using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace CodePiler.Core.Deobfuscation;

class Renamer
{
    readonly ModuleDefMD module;
    readonly bool shortIsBad;
    readonly List<TypeDef> types;
    readonly Dictionary<TypeDef, HashSet<string>> taken = new();
    readonly Dictionary<MethodDef, MethodDef> parent = new();
    readonly List<(MemberRef Ref, IMemberDef Def)> memberRefs = new();
    readonly List<(CANamedArgument Arg, IMemberDef Def)> namedArgs = new();
    readonly Dictionary<IMemberDef, string> hints = new();
    int count, closures;

    public Renamer(ModuleDefMD m, bool shortIsBad)
    {
        module = m;
        // xaml looks stuff up by name so leave borderline names alone there
        this.shortIsBad = shortIsBad && !m.Resources.Any(r => r.Name.String.EndsWith(".g.resources"));
        types = m.GetTypes().Where(t => !t.IsGlobalModuleType).ToList();
    }

    bool Bad(string s) => NameCheck.IsBad(s, shortIsBad);

    public int Run()
    {
        CollectRefs();
        RestoreProps();
        LinkOverrides();
        var oldNames = types.ToDictionary(t => t, t => t.ReflectionFullName);

        ReadDesigner();
        RenameNamespaces();
        RenameTypes();
        foreach (var t in types) RenameGenericParams(t);
        foreach (var t in types) FindHints(t);
        foreach (var t in types) RenameFields(t);
        foreach (var t in types) RenameProps(t);
        foreach (var t in types) RenameMethods(t);
        foreach (var t in types) RenameParams(t);

        foreach (var (r, d) in memberRefs) r.Name = d.Name;
        foreach (var m in types.SelectMany(t => t.Methods).Where(m => m.IsPublic && m.HasOverrides))
            foreach (var o in m.Overrides.ToList())
                if (o.MethodDeclaration.Name == m.Name && o.MethodDeclaration.DeclaringType is TypeDef { IsInterface: true }) m.Overrides.Remove(o);
        foreach (var (a, d) in namedArgs) a.Name = d.Name;
        FixResources(oldNames);
        return count;
    }

    void Set(IMemberDef d, string name)
    {
        if (d.Name == name) return;
        d.Name = name;
        count++;
    }

    // everything in one inheritance chain shares a pot so nothing hides anything by accident
    HashSet<string> Pot(TypeDef t)
    {
        var root = t;
        for (var b = t.BaseType?.ScopeType as TypeDef; b != null && b != root; b = b.BaseType?.ScopeType as TypeDef) root = b;
        if (taken.TryGetValue(root, out var set)) return set;
        set = [];
        foreach (var x in types)
        {
            var r = x;
            for (var b = x.BaseType?.ScopeType as TypeDef; b != null; b = b.BaseType?.ScopeType as TypeDef) r = b;
            if (r != root) continue;
            set.Add(Plain(x.Name));
            foreach (var n in x.NestedTypes) set.Add(Plain(n.Name));
            foreach (var m in x.Methods.Where(m => !Bad(m.Name))) set.Add(m.Name);
            foreach (var f in x.Fields.Where(f => !Bad(f.Name))) set.Add(f.Name);
            foreach (var p in x.Properties.Where(p => !Bad(p.Name))) set.Add(p.Name);
            foreach (var e in x.Events.Where(e => !Bad(e.Name))) set.Add(e.Name);
        }
        return taken[root] = set;
    }

    static string Plain(string n) => n.IndexOf('`') is > 0 and var i ? n[..i] : n;

    static string Unique(HashSet<string> pot, string want, bool numberFirst = false)
    {
        if (NameCheck.IsKeyword(want)) want += "Value";
        if (!numberFirst && pot.Add(want)) return want;
        for (int i = numberFirst ? 1 : 2; ; i++)
            if (pot.Add(want + i)) return want + i;
    }

    void CollectRefs()
    {
        void Add(object o)
        {
            if (o is MethodSpec ms) o = ms.Method;
            if (o is not MemberRef r || r.DeclaringType?.ScopeType is not TypeDef) return;
            IMemberDef d = r.IsMethodRef ? r.ResolveMethod() : r.ResolveField();
            if (d != null) memberRefs.Add((r, d));
        }
        void Attrs(IHasCustomAttribute h)
        {
            foreach (var ca in h.CustomAttributes)
            {
                if (ca.AttributeType?.ScopeType is not TypeDef t) continue;
                foreach (var n in ca.NamedArguments)
                {
                    IMemberDef d = n.IsProperty ? t.FindProperty(n.Name) : t.FindField(n.Name);
                    if (d != null) namedArgs.Add((n, d));
                }
            }
        }
        foreach (var t in module.GetTypes())
        {
            Attrs(t);
            foreach (var f in t.Fields) Attrs(f);
            foreach (var p in t.Properties) Attrs(p);
            foreach (var m in t.Methods)
            {
                Attrs(m);
                foreach (var o in m.Overrides) { Add(o.MethodDeclaration); Add(o.MethodBody); }
                if (m.Body != null) foreach (var i in m.Body.Instructions) Add(i.Operand);
            }
        }
    }

    // some obfuscators drop the property rows and leave the bare get/set methods behind
    void RestoreProps()
    {
        foreach (var t in types)
        {
            if (NameCheck.IsCompilerMade(t.Name)) continue;
            var loose = t.Methods.Where(m => !m.IsConstructor && !m.IsGetter && !m.IsSetter && !m.IsAddOn && !m.IsRemoveOn && MadeByCompiler(m)).ToList();
            var getters = loose.Where(m => m.HasReturnType && m.MethodSig.Params.Count == 0 && IsPlain(m, 3)).ToDictionary(m => m, Backing);
            var setters = loose.Where(m => !m.HasReturnType && m.MethodSig.Params.Count == 1 && IsPlain(m, 4)).ToList();

            foreach (var (g, field) in getters)
            {
                if (field == null || field.DeclaringType != t) continue;
                var s = setters.FirstOrDefault(x => Backing(x) == field && x.IsStatic == g.IsStatic);
                var sig = g.IsStatic ? PropertySig.CreateStatic(g.ReturnType) : PropertySig.CreateInstance(g.ReturnType);
                var p = new PropertyDefUser("", sig) { GetMethod = g };
                g.IsSpecialName = true;
                if (s != null)
                {
                    p.SetMethod = s;
                    s.IsSpecialName = true;
                }
                t.Properties.Add(p);
            }
        }
    }

    static bool MadeByCompiler(IHasCustomAttribute x) => x.CustomAttributes.Any(c => c.TypeFullName == "System.Runtime.CompilerServices.CompilerGeneratedAttribute");

    static bool IsPlain(MethodDef m, int max) => m.Body != null && m.Body.Instructions.Count(i => i.OpCode.Code != Code.Nop) <= max;

    MethodDef Root(MethodDef m)
    {
        while (parent.TryGetValue(m, out var p) && p != m) m = p;
        return m;
    }

    void Link(MethodDef a, MethodDef b)
    {
        a = Root(a);
        b = Root(b);
        if (a != b) parent[a] = b;
    }

    static bool Match(MethodDef a, MethodDef b)
    {
        if (a.Name != b.Name || a.MethodSig.Params.Count != b.MethodSig.Params.Count || a.MethodSig.GenParamCount != b.MethodSig.GenParamCount) return false;
        // generics in the base make exact compare annoying, count is good enough there
        if (b.DeclaringType.HasGenericParameters) return true;
        return new SigComparer().Equals(a.MethodSig, b.MethodSig);
    }

    void LinkOverrides()
    {
        foreach (var t in types)
        {
            foreach (var m in t.Methods.Where(m => m.IsVirtual))
            {
                foreach (var o in m.Overrides)
                    if (o.MethodDeclaration.DeclaringType?.ScopeType is TypeDef && o.MethodDeclaration.ResolveMethodDef() is { } d) Link(m, d);
                if (m.IsNewSlot) continue;
                for (var b = t.BaseType?.ScopeType as TypeDef; b != null; b = b.BaseType?.ScopeType as TypeDef)
                    if (b.Methods.FirstOrDefault(x => x.IsVirtual && Match(m, x)) is { } hit)
                    {
                        Link(m, hit);
                        break;
                    }
            }

            var faces = new HashSet<TypeDef>();
            void Walk(TypeDef x)
            {
                foreach (var i in x.Interfaces)
                    if (i.Interface?.ScopeType is TypeDef d && faces.Add(d)) Walk(d);
            }
            Walk(t);
            foreach (var im in faces.SelectMany(f => f.Methods))
                for (var c = t; c != null; c = c.BaseType?.ScopeType as TypeDef)
                    if (c.Methods.FirstOrDefault(x => x.IsVirtual && Match(x, im)) is { } hit)
                    {
                        Link(hit, im);
                        break;
                    }
        }
    }

    // InitializeComponent leaks all the real control names, free loot
    void ReadDesigner()
    {
        foreach (var t in types)
        {
            foreach (var m in t.Methods.Where(m => m.Body != null && !m.IsStatic))
            {
                var il = m.Body.Instructions.Where(i => i.OpCode.Code != Code.Nop).ToList();
                bool designer = !m.HasReturnType && m.MethodSig.Params.Count == 0 && !m.IsConstructor
                    && il.Any(i => i.Operand is IMethod { Name.String: "SuspendLayout" or "set_AutoScaleMode" or "set_AutoScaleDimensions" });
                if (designer) hints[m] = "InitializeComponent";

                for (int i = 2; i < il.Count; i++)
                {
                    if (il[i].Operand is not IMethod { IsMethod: true } c) continue;
                    string cn = c.Name;
                    if (designer && cn is "set_Name" or "set_Text" && il[i - 1].OpCode.Code == Code.Ldstr)
                    {
                        string s = il[i - 1].Operand.ToString();
                        IMemberDef who = il[i - 2].OpCode.Code == Code.Ldfld ? (il[i - 2].Operand as IField).ResolveFieldDef() : il[i - 2].IsLdarg() ? t : null;
                        if (who == null) continue;
                        if (cn == "set_Name" && !NameCheck.IsBroken(s)) hints[who] = s;
                        else if (cn == "set_Text" && who is FieldDef fd && !hints.ContainsKey(who))
                        {
                            var word = new string(s.Where(char.IsAsciiLetter).Take(20).ToArray());
                            if (word.Length > 1) hints[who] = NameIdeas.Camel(word) + fd.FieldType.TypeName;
                        }
                    }
                    else if (cn.StartsWith("add_") && il[i - 1].OpCode.Code == Code.Newobj && il[i - 2].OpCode.Code is Code.Ldftn or Code.Ldvirtftn && il[i - 2].Operand is MethodDef h && !hints.ContainsKey(h))
                    {
                        int k = i - 3;
                        if (k >= 0 && il[k].OpCode.Code == Code.Dup) k--;
                        if (k >= 0) k--; // delegate target
                        IMemberDef src = k >= 0 && il[k].OpCode.Code == Code.Ldfld ? (il[k].Operand as IField).ResolveFieldDef() : t;
                        if (src != null) eventHandlers.TryAdd(h, (src, cn[4..]));
                    }
                }
            }
        }
    }

    readonly Dictionary<MethodDef, (IMemberDef Src, string Event)> eventHandlers = new();

    void RenameNamespaces()
    {
        string root = SafeRoot(module.Assembly?.Name ?? module.Name);
        var map = new Dictionary<string, string>();
        int n = 1;
        // if everything got flattened into the global namespace put it somewhere normal
        bool flat = module.Types.Where(t => !t.IsGlobalModuleType && !NameCheck.IsCompilerMade(t.Name)).All(t => t.Namespace == "");
        foreach (var t in module.Types)
        {
            if (t.IsGlobalModuleType || NameCheck.IsCompilerMade(t.Name)) continue;
            string ns = t.Namespace;
            if (ns == "" ? !flat : !ns.Split('.').Any(Bad)) continue;
            if (!map.TryGetValue(ns, out var fresh)) map[ns] = fresh = map.Count == 0 ? root : $"{root}.Part{++n}";
            t.Namespace = fresh;
        }
    }

    static string SafeRoot(string s)
    {
        s = new string(s.Select(c => char.IsLetterOrDigit(c) || c is '_' or '.' ? c : '_').ToArray()).Trim('.');
        return s == "" ? "App" : char.IsDigit(s[0]) ? "_" + s : s;
    }

    void RenameTypes()
    {
        var used = types.Where(t => !Bad(t.Name)).Select(t => Plain(t.Name)).ToHashSet();
        foreach (var part in types.SelectMany(t => t.Namespace.String.Split('.'))) used.Add(part);

        foreach (var t in types.OrderBy(t => t.IsInterface))
        {
            if (!Bad(Plain(t.Name))) continue;
            string arity = t.GenericParameters.Count - (t.DeclaringType?.GenericParameters.Count ?? 0) is > 0 and var g ? "`" + g : "";
            bool made = t.IsNested && t.CustomAttributes.Any(c => c.TypeFullName == "System.Runtime.CompilerServices.CompilerGeneratedAttribute");
            bool machine = t.Interfaces.Any(i => i.Interface.FullName == "System.Runtime.CompilerServices.IAsyncStateMachine");

            if (IsBlobHolder(t))
            {
                foreach (var b in t.NestedTypes.Where(b => b.HasClassLayout)) Set(b, "__StaticArrayInitTypeSize=" + b.ClassSize);
                Set(t, "<PrivateImplementationDetails>" + (blobHolders++ > 0 || module.Find("<PrivateImplementationDetails>", true) != null ? "{" + blobHolders + "}" : ""));
                continue;
            }
            if (machine || made)
            {
                bool iter = t.Interfaces.Any(i => i.Interface.FullName == "System.Collections.IEnumerator");
                bool cache = t.Fields.Any(f => f.IsStatic && f.FieldType.ToTypeDefOrRef() == t);
                string cn = machine || iter ? $"<Step>d__{closures++}" : cache ? "<>c" : $"<>c__DisplayClass{closures++}_0";
                Set(t, cn + arity);
                continue;
            }
            Set(t, Unique(used, TypeIdea(t, out bool num), num) + arity);
        }
    }

    int blobHolders;

    static bool IsBlobHolder(TypeDef t) => !t.IsNested && t.HasFields && t.Fields.All(f => f.IsStatic && (f.HasFieldRVA || f.FieldType.ElementType is ElementType.I4 or ElementType.I8)) && t.Fields.Any(f => f.HasFieldRVA && f.FieldType.ToTypeDefOrRef() is TypeDef { HasClassLayout: true });

    string TypeIdea(TypeDef t, out bool number)
    {
        number = false;
        if (hints.TryGetValue(t, out var h)) return NameIdeas.Pascal(h);
        if (module.EntryPoint is MethodDef ep && ep.DeclaringType == t) return "Program";

        string b = t.BaseType?.FullName ?? "";
        number = true;
        if (t.IsInterface)
        {
            var impl = types.Where(x => x.Interfaces.Any(i => i.Interface?.ScopeType == t)).ToList();
            if (impl.Count != 1 || NameCheck.IsBroken(Plain(impl[0].Name)) || impl[0].Name.String.StartsWith("<")) return "IContract";
            number = false;
            return "I" + Plain(impl[0].Name);
        }
        if (t.IsEnum) return "Kind";
        if (t.IsDelegate) return "Callback";
        if (b == "System.Windows.Forms.Form") return "Form";
        if (b == "System.Windows.Forms.UserControl") return "UserControl";
        if (b == "System.Windows.Window") return "Window";

        number = false;
        if (b == "System.EventArgs") return "CustomEventArgs";
        if (b == "System.Attribute") return "CustomAttribute";
        if (b.EndsWith("Exception")) return "Custom" + (b == "System.Exception" ? "Exception" : t.BaseType.Name);
        if (b == "System.Configuration.ApplicationSettingsBase") return "Settings";
        if (t.Fields.Any(f => f.IsStatic && f.FieldType.FullName == "System.Resources.ResourceManager")) return "Resources";
        if (b != "System.Object" && b != "System.ValueType" && b != "" && t.BaseType.ScopeType is TypeRef r && !NameCheck.IsBroken(Plain(r.Name))) return "Custom" + Plain(r.Name);

        if (NameIdeas.Theme(t) is { } theme) return theme;
        number = true;
        if (t.Methods.All(m => m.IsStatic) && t.Methods.Count > 0) return "Helper";
        if (t.IsValueType || t.Methods.All(m => m.IsConstructor || m.IsGetter || m.IsSetter || m.Body?.Instructions.Count < 6)) return "Model";
        return "Class";
    }

    void RenameGenericParams(TypeDef t)
    {
        void Do(IList<GenericParam> ps)
        {
            for (int i = 0; i < ps.Count; i++)
                if (NameCheck.IsBroken(ps[i].Name) || ps[i].Name == "" || shortIsBad && !ps[i].Name.String.StartsWith("T")) ps[i].Name = ps.Count == 1 ? "T" : "T" + (i + 1);
        }
        Do(t.GenericParameters);
        foreach (var m in t.Methods) Do(m.GenericParameters);
    }

    // this.x = foo.Width  ->  x is prolly the width
    void FindHints(TypeDef t)
    {
        foreach (var m in t.Methods.Where(m => m.Body != null))
        {
            var il = m.Body.Instructions.Where(i => i.OpCode.Code != Code.Nop).ToList();
            for (int i = 1; i < il.Count; i++)
            {
                var f = (il[i].Operand as IField is { IsField: true } a ? a : null)?.ResolveFieldDef();
                if (f != null && il[i].OpCode.Code is Code.Stfld or Code.Stsfld && il[i - 1].Operand is IMethod { IsMethod: true } g && g.Name.String.StartsWith("get_") && !Bad(g.Name.String[4..]))
                    hints.TryAdd(f, NameIdeas.Camel(g.Name.String[4..]));
                var pf = (il[i - 1].Operand as IField is { IsField: true } c ? c : null)?.ResolveFieldDef();
                if (pf != null && il[i - 1].OpCode.Code is Code.Ldfld or Code.Ldsfld && il[i].Operand is IMethod { IsMethod: true } s && s.Name.String.StartsWith("set_") && !Bad(s.Name.String[4..]) && pf.FieldType.IsPrimitive | pf.FieldType.ElementType == ElementType.String)
                    hints.TryAdd(pf, NameIdeas.Camel(s.Name.String[4..]));
            }
        }
    }

    void RenameFields(TypeDef t)
    {
        var pot = Pot(t);
        bool machine = t.Interfaces.Any(i => i.Interface.FullName == "System.Runtime.CompilerServices.IAsyncStateMachine");
        int n = 0;
        foreach (var f in t.Fields)
        {
            if (!Bad(f.Name) || f.IsRuntimeSpecialName) continue;
            if (t.IsEnum)
            {
                if (f.IsLiteral) Set(f, Unique(pot, "Value" + f.Constant?.Value?.ToString().Replace('-', '_')));
                else Set(f, "value__");
                continue;
            }
            string type = f.FieldType.FullName;
            if (NameCheck.IsCompilerMade(t.Name))
            {
                string basic = NameIdeas.ForType(f.FieldType);
                string cn = f.IsStatic ? f.FieldType.ToTypeDefOrRef() == t ? "<>9" : $"<>9__{n++}_0"
                    : t.DeclaringType != null && f.FieldType.ToTypeDefOrRef()?.ScopeType == t.DeclaringType ? "<>4__this"
                    : machine && type.Contains("MethodBuilder") ? "<>t__builder"
                    : machine && type.Contains("Awaiter") ? $"<>u__{++n}"
                    : machine && type == "System.Int32" && !pot.Contains("<>1__state") ? "<>1__state"
                    : basic;
                Set(f, Unique(pot, cn));
                continue;
            }
            if (type == "System.ComponentModel.IContainer" && pot.Add("components"))
            {
                Set(f, "components");
                continue;
            }
            string want = hints.TryGetValue(f, out var h) ? h : NameIdeas.ForType(f.FieldType);
            bool control = hints.ContainsKey(f) && t.Methods.Any(m => hints.GetValueOrDefault(m) == "InitializeComponent");
            if (f.IsLiteral || f.IsPublic) want = NameIdeas.Pascal(want);
            else if (!control) want = "_" + want.TrimStart('_');
            Set(f, Unique(pot, want));
        }
    }

    void RenameProps(TypeDef t)
    {
        var pot = Pot(t);
        foreach (var p in t.Properties)
        {
            var acc = p.GetMethod ?? p.SetMethod;
            if (acc == null) continue;
            if (Bad(p.Name.String.Split('.').Last()))
            {
                string linked = hints.GetValueOrDefault(Root(acc));
                var backing = Backing(p.GetMethod);
                string want = linked ?? NameIdeas.Pascal((backing != null && hints.TryGetValue(backing, out var h) ? h : NameIdeas.ForType(p.PropertySig.RetType)).TrimStart('_'));
                string name = p.PropertySig.Params.Count > 0 ? "Item" : linked ?? Unique(pot, want);
                hints[Root(acc)] = name;
                Set(p, name);
                if (backing != null && backing.IsPrivate && backing.CustomAttributes.Any(c => c.TypeFullName.EndsWith("CompilerGeneratedAttribute"))) Set(backing, $"<{name}>k__BackingField");
            }
            string last = p.Name.String.Split('.').Last();
            if (p.GetMethod != null && Bad(p.GetMethod.Name)) Set(p.GetMethod, "get_" + last);
            if (p.SetMethod != null && Bad(p.SetMethod.Name)) Set(p.SetMethod, "set_" + last);
        }
        foreach (var e in t.Events)
        {
            if (e.AddMethod == null) continue;
            if (Bad(e.Name))
            {
                string linked = hints.GetValueOrDefault(Root(e.AddMethod));
                string name = linked ?? Unique(pot, "Changed");
                hints[Root(e.AddMethod)] = name;
                var fld = e.AddMethod.Body?.Instructions.Select(i => i.Operand as FieldDef).FirstOrDefault(x => x != null);
                Set(e, name);
                if (fld != null) Set(fld, name);
            }
            if (Bad(e.AddMethod.Name)) Set(e.AddMethod, "add_" + e.Name);
            if (e.RemoveMethod != null && Bad(e.RemoveMethod.Name)) Set(e.RemoveMethod, "remove_" + e.Name);
        }
    }

    static FieldDef Backing(MethodDef g)
    {
        var il = g?.Body?.Instructions.Where(i => i.OpCode.Code != Code.Nop).ToList();
        return il is { Count: <= 6 } ? il.Select(i => i.Operand as FieldDef).FirstOrDefault(f => f != null) : null;
    }

    void RenameMethods(TypeDef t)
    {
        var pot = Pot(t);
        int lambdas = 0;
        foreach (var m in t.Methods)
        {
            if (m.IsConstructor || m.IsRuntimeSpecialName || !Bad(m.Name) || m.IsGetter || m.IsSetter || m.IsAddOn || m.IsRemoveOn) continue;

            var root = Root(m);
            if (groupNames.TryGetValue(root, out var done))
            {
                Set(m, done);
                continue;
            }
            // someone in the family might still have the real name
            string real = parent.Count == 0 ? null : types.SelectMany(x => x.Methods).FirstOrDefault(x => x.IsVirtual && Root(x) == root && !Bad(x.Name))?.Name;
            if (real == null && m.Overrides.FirstOrDefault().MethodDeclaration is { } decl && !Bad(decl.Name)) real = decl.Name;

            string name;
            if (real != null) name = real;
            else if (hints.TryGetValue(m, out var h)) name = Unique(pot, h);
            else if (module.EntryPoint == m) name = "Main";
            else if (NameCheck.IsCompilerMade(t.Name) || m.CustomAttributes.Any(c => c.TypeFullName.EndsWith("CompilerGeneratedAttribute"))) name = Unique(pot, $"<Step>b__{lambdas++}_0");
            else if (eventHandlers.TryGetValue(m, out var ev)) name = Unique(pot, Plain(ev.Src.Name).TrimStart('_') + "_" + ev.Event);
            else name = Unique(pot, NameIdeas.ForMethod(m, f => f.ResolveFieldDef()?.Name ?? f.Name));

            groupNames[root] = name;
            Set(m, name);
        }
    }

    readonly Dictionary<MethodDef, string> groupNames = new();

    void RenameParams(TypeDef t)
    {
        foreach (var m in t.Methods)
        {
            var pot = new HashSet<string>();
            foreach (var p in m.Parameters)
            {
                if (p.IsHiddenThisParameter) continue;
                if (p.HasParamDef && !Bad(p.Name)) pot.Add(p.Name);
            }
            foreach (var p in m.Parameters)
            {
                if (p.IsHiddenThisParameter || p.HasParamDef && !NameCheck.IsBroken(p.Name) && !(shortIsBad && NameCheck.IsShort(p.Name) && p.Name is not ("x" or "y" or "e" or "ex" or "id" or "i"))) continue;
                if (!p.HasParamDef) p.CreateParamDef();
                string type = p.Type.TypeName;
                string want = m.IsSetter && p.MethodSigIndex == m.MethodSig.Params.Count - 1 ? "value"
                    : type.EndsWith("EventArgs") ? "e"
                    : type == "Object" && m.MethodSig.Params.Count == 2 && m.MethodSig.Params[1].TypeName.EndsWith("EventArgs") ? "sender"
                    : m == module.EntryPoint ? "args"
                    : m.Name == "Dispose" && type == "Boolean" ? "disposing"
                    : ParamHint(m, p) ?? NameIdeas.ForType(p.Type);
                Set2(p, Unique(pot, want));
            }
        }
    }

    void Set2(Parameter p, string n)
    {
        p.Name = n;
        count++;
    }

    static string ParamHint(MethodDef m, Parameter p)
    {
        if (m.Body == null) return null;
        var il = m.Body.Instructions;
        for (int i = 0; i + 1 < il.Count; i++)
        {
            if (!il[i].IsLdarg() || il[i].GetParameter(m.Parameters) != p) continue;
            var next = il[i + 1];
            if (next.OpCode.Code is Code.Stfld or Code.Stsfld && next.Operand is IField f && f.ResolveFieldDef() is { } fd)
            {
                string n = fd.Name;
                if (n.StartsWith("<") && n.IndexOf('>') is > 1 and var e) n = n[1..e];
                n = NameIdeas.Camel(n.TrimStart('_'));
                if (!NameCheck.IsBroken(n)) return n;
            }
            if (next.Operand is IMethod { IsMethod: true } c && c.Name.String.StartsWith("set_") && c.Name.String.Length > 6) return NameIdeas.Camel(c.Name.String[4..]);
        }
        return null;
    }

    void FixResources(Dictionary<TypeDef, string> oldNames)
    {
        var moved = new Dictionary<string, string>();
        foreach (var (t, old) in oldNames)
        {
            if (t.ReflectionFullName == old) continue;
            var r = module.Resources.FirstOrDefault(r => r.Name == old + ".resources");
            if (r == null) continue;
            r.Name = t.ReflectionFullName.Replace('+', '.') + ".resources";
            moved[old] = t.ReflectionFullName.Replace('+', '.');
        }

        // Properties.Resources grabs its stuff by string
        var res = types.FirstOrDefault(t => t.Name == "Resources");
        foreach (var t in types)
            foreach (var m in t.Methods.Where(m => m.Body != null))
                for (int i = 0; i + 1 < m.Body.Instructions.Count; i++)
                {
                    var ins = m.Body.Instructions[i];
                    if (ins.OpCode.Code != Code.Ldstr) continue;
                    string s = ins.Operand.ToString();
                    if (moved.TryGetValue(s, out var now)) ins.Operand = now;
                    else if (t == res && module.Resources.FirstOrDefault(r => r.Name == s + ".resources") is { } mine)
                    {
                        mine.Name = t.ReflectionFullName + ".resources";
                        ins.Operand = t.ReflectionFullName;
                        moved[s] = t.ReflectionFullName;
                    }
                }
    }
}
