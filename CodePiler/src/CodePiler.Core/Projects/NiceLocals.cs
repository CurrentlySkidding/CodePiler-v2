using System.Text.RegularExpressions;
using CodePiler.Core.Deobfuscation;
using ICSharpCode.Decompiler.IL;
using ICSharpCode.Decompiler.IL.Transforms;
using ICSharpCode.Decompiler.TypeSystem;

namespace CodePiler.Core.Projects;

// num, num2, flag3... nobody writes that
partial class NiceLocals : IILTransform
{
    [GeneratedRegex(@"^(num|flag|text|array|obj|val|result|list|dictionary|enumerable|b|s|c|ptr|value|item)(\d*)$")]
    private static partial Regex Lazy();

    // sHA, xML etc
    [GeneratedRegex(@"^[a-z][A-Z0-9]{2,}$")]
    private static partial Regex Shouty();

    static readonly string[] verbs = ["GetOrCreate", "Get", "Read", "Load", "Create", "Parse", "Find", "Fetch", "Build", "Make", "Compute", "Calculate", "Download", "Select", "Resolve", "Decode", "Encode", "Convert", "To"];
    static readonly HashSet<string> dullParams = ["value", "obj", "item", "args", "format", "arg0", "arg1", "arg2", "s", "a", "b", "x", "y", "c", "d", "str", "str0", "str1", "str2", "o", "input", "source", "left", "right", "object", "key", "index", "val1", "val2", "text", "values", "t", "state", "number", "flag", "e", "result"];
    static readonly HashSet<string> dullCalls = ["string", "value", "item", "type", "int32", "array", "list", "current", "result", "enumerator", "default", "hashcode", "first", "last", "instance", "awaiter", "async", "double", "boolean", "int64", "char", "object", "single", "byte", "next", "chars"];

    public void Run(ILFunction root, ILTransformContext context)
    {
        if (root.Parent != null) return;
        foreach (var v in root.Descendants.OfType<ILFunction>().Append(root).SelectMany(f => f.Variables))
        {
            if (v.Name == null || !v.HasGeneratedName || v.Kind == VariableKind.Parameter) continue;
            if (v.Name.StartsWith("chars") && v.Type.IsKnownType(KnownTypeCode.Char)) v.Name = "c" + v.Name[5..];
            else if (Shouty().IsMatch(v.Name)) v.Name = v.Name.ToLowerInvariant();
        }

        var all = root.Descendants.OfType<ILFunction>().Append(root).SelectMany(f => f.Variables).Distinct().ToList();
        var used = all.Where(v => v.Name != null && !IsLazy(v)).Select(v => v.Name).ToHashSet();
        foreach (var f in root.Descendants.OfType<ILFunction>().Append(root))
        {
            foreach (var p in f.Parameters) used.Add(p.Name);
            if (f.Name != null) used.Add(f.Name);
        }

        // one source var can be split into several IL ones that share a name, keep em together
        foreach (var g in all.Where(IsLazy).GroupBy(v => v.Name).OrderBy(g => g.Key.Length).ThenBy(g => g.Key))
        {
            string basic = Lazy().Match(g.Key).Groups[1].Value;
            string want = Guess(g.ToList()) ?? basic;
            string name = want;
            for (int i = 2; !used.Add(name); i++) name = want + i;
            foreach (var v in g) v.Name = name;
        }
    }

    static bool IsLazy(ILVariable v) => v.Kind != VariableKind.Parameter && v.HasGeneratedName && v.Name != null && Lazy().IsMatch(v.Name);

    static string Guess(List<ILVariable> vars)
    {
        bool isBool = vars[0].Type.IsKnownType(KnownTypeCode.Boolean);
        var stores = vars.SelectMany(v => v.StoreInstructions).OfType<StLoc>().ToList();
        foreach (var st in stores)
            if (FromValue(st.Value, isBool) is { } n) return n;

        foreach (var ld in vars.SelectMany(v => v.LoadInstructions))
        {
            var p = ld.Parent;
            if (p is not CallInstruction call)
            {
                if (p is StObj { Target: LdFlda or LdsFlda } so && so.Value == ld) return Ok(((IInstructionWithFieldOperand)so.Target).Field.Name);
                continue;
            }
            if (call.Method.IsAccessor && call.Method.Name.StartsWith("set_") && ld.ChildIndex == call.Arguments.Count - 1) return Ok(call.Method.Name[4..]);
            var prm = call.GetParameter(ld.ChildIndex);
            if (prm != null && prm.Name.Length > 2 && !dullParams.Contains(prm.Name) && Ok(prm.Name) is { } pn) return pn;
        }

        if (isBool || !vars[0].Type.GetStackType().IsIntegerType()) return null;
        foreach (var st in stores)
        {
            if (st.Value is not BinaryNumericInstruction { Operator: BinaryNumericOperator.Add } add || add.Left is not LdLoc l || !vars.Contains(l.Variable)) continue;
            return add.Right is LdcI4 { Value: 1 } ? "count" : "total";
        }
        return null;
    }

    static string FromValue(ILInstruction v, bool isBool)
    {
        while (v is Conv or UnboxAny or CastClass or Await or IsInst) v = v.Children[0];
        switch (v)
        {
            case LdLen: return "length";
            case LdObj { Target: IInstructionWithFieldOperand f }: return Ok(f.Field.Name);
            case CallInstruction c when c is not NewObj:
                string n = c.Method.Name;
                if (n.StartsWith("get_")) return Ok(n[4..]);
                if (n.EndsWith("Async")) n = n[..^5];
                if (isBool) return n is "Contains" or "ContainsKey" or "Any" or "Exists" ? "exists" : n.StartsWith("Try") ? "ok" : n.StartsWith("Is") || n.StartsWith("Has") || n.StartsWith("Can") ? Ok(n) : null;
                foreach (var verb in verbs)
                    if (n.StartsWith(verb) && n.Length > verb.Length + 1 && char.IsUpper(n[verb.Length])) return Ok(n[verb.Length..]);
                return n switch { "ReadLine" => "line", "Replace" or "Trim" or "ToLower" or "ToUpper" => null, "Substring" => "part", "Join" => "joined", "IndexOf" or "LastIndexOf" => "index", _ => null };
        }
        return null;
    }

    static string Ok(string s)
    {
        if (string.IsNullOrEmpty(s) || NameCheck.IsBroken(s) || NameCheck.IsCompilerMade(s)) return null;
        s = NameIdeas.Camel(s.TrimStart('_'));
        return s.Length < 3 || s.Length > 28 || dullCalls.Contains(s.ToLowerInvariant()) || NameCheck.IsKeyword(s) ? null : s;
    }
}
