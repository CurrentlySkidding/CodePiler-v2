using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace CodePiler.Core.Deobfuscation;

// guesses what something shouldve been called based on what it does
static class NameIdeas
{
    static readonly Dictionary<string, string> simple = new()
    {
        ["String"] = "text", ["Boolean"] = "flag", ["Int32"] = "number", ["UInt32"] = "number", ["Int64"] = "number", ["UInt64"] = "number",
        ["Int16"] = "number", ["UInt16"] = "number", ["Byte"] = "value", ["SByte"] = "value", ["Single"] = "amount", ["Double"] = "amount", ["Decimal"] = "amount",
        ["Char"] = "letter", ["Object"] = "obj", ["DateTime"] = "date", ["TimeSpan"] = "duration", ["Guid"] = "id", ["Exception"] = "ex",
        ["CancellationToken"] = "token", ["EventArgs"] = "e", ["IntPtr"] = "handle", ["StringBuilder"] = "builder", ["Dictionary`2"] = "map", ["Type"] = "type"
    };

    // class -> what kinda thing lives in there
    static readonly (string Prefix, string Name)[] themes =
    [
        ("System.Net.Http", "ApiClient"), ("System.Net.Sockets", "SocketClient"), ("System.Net.Mail", "Mailer"), ("System.Net", "WebClientHelper"),
        ("System.Security.Cryptography", "CryptoHelper"), ("System.Data", "Database"), ("Microsoft.Data", "Database"), ("Microsoft.Win32", "RegistryHelper"),
        ("System.Text.Json", "JsonHelper"), ("Newtonsoft.Json", "JsonHelper"), ("System.Xml", "XmlHelper"), ("System.IO.Compression", "ZipHelper"),
        ("System.IO", "FileHelper"), ("System.Drawing", "Painter"), ("System.Diagnostics", "ProcessHelper"), ("System.Text.RegularExpressions", "TextParser"),
        ("System.Threading", "Worker"), ("System.Reflection", "ReflectionHelper"), ("System.Management", "SystemInfo"), ("System.Console", "ConsoleApp"), ("System.Math", "MathHelper"),
        ("System.Collections", "Store")
    ];

    // what the call is, what to call the method around it (void one, then one that returns stuff), and how much it says about the method
    static readonly Dictionary<string, (string Does, string Gives, int Weight)> callNames = new()
    {
        ["System.IO.File.ReadAllText"] = ("LoadFile", "ReadFile", 9), ["System.IO.File.ReadAllLines"] = ("LoadFile", "ReadLines", 9), ["System.IO.File.ReadAllBytes"] = ("LoadFile", "ReadBytes", 9),
        ["System.IO.File.WriteAllText"] = ("SaveFile", "SaveFile", 9), ["System.IO.File.WriteAllLines"] = ("SaveFile", "SaveFile", 9), ["System.IO.File.WriteAllBytes"] = ("SaveFile", "SaveFile", 9),
        ["System.IO.File.AppendAllText"] = ("AppendFile", "AppendFile", 9), ["System.IO.File.Delete"] = ("DeleteFile", "DeleteFile", 7), ["System.IO.File.Copy"] = ("CopyFile", "CopyFile", 7),
        ["System.IO.File.Move"] = ("MoveFile", "MoveFile", 7), ["System.IO.File.Exists"] = ("CheckFile", "FileExists", 3), ["System.IO.Directory.GetFiles"] = ("ScanFiles", "GetFiles", 6),
        ["Newtonsoft.Json.JsonConvert.DeserializeObject"] = ("LoadData", "ParseJson", 8), ["Newtonsoft.Json.JsonConvert.SerializeObject"] = ("SaveData", "ToJson", 8),
        ["System.Text.Json.JsonSerializer.Deserialize"] = ("LoadData", "ParseJson", 8), ["System.Text.Json.JsonSerializer.Serialize"] = ("SaveData", "ToJson", 8),
        ["System.Security.Cryptography.HashAlgorithm.ComputeHash"] = ("ComputeHash", "ComputeHash", 8), ["System.Diagnostics.Process.Start"] = ("StartProcess", "StartProcess", 7),
        ["System.Windows.Forms.MessageBox.Show"] = ("ShowMessage", "AskUser", 4), ["System.Windows.MessageBox.Show"] = ("ShowMessage", "AskUser", 4), ["System.Random.Next"] = ("Roll", "GetRandom", 5),
        ["System.Convert.ToBase64String"] = ("Encode", "ToBase64", 5), ["System.Convert.FromBase64String"] = ("Decode", "FromBase64", 5), ["System.Environment.Exit"] = ("Quit", "Quit", 5),
        ["System.IO.Stream.Write"] = ("WriteData", "WriteData", 4), ["System.IO.Stream.Read"] = ("ReadData", "ReadData", 4), ["System.Console.ReadLine"] = ("ReadInput", "ReadInput", 4), ["System.Console.ReadKey"] = ("WaitForKey", "WaitForKey", 4),
        ["System.Text.Encoding.GetString"] = (null, "DecodeText", 2), ["System.Text.Encoding.GetBytes"] = (null, "EncodeText", 2), ["System.Int32.Parse"] = (null, "ParseNumber", 3), ["System.Int32.TryParse"] = (null, "TryParseNumber", 3),
        ["System.String.Split"] = (null, "SplitText", 1), ["System.String.Join"] = (null, "JoinText", 1), ["System.String.Replace"] = (null, "ReplaceText", 1), ["System.String.Format"] = (null, "FormatText", 1),
        ["System.Console.WriteLine"] = ("Print", null, 2), ["System.Console.Write"] = ("Print", null, 2), ["System.Threading.Thread.Sleep"] = ("Wait", null, 1)
    };

    static readonly HashSet<string> boring = ["Concat", "ToString", "Equals", "GetHashCode", "GetType", "Dispose", "Add", "MoveNext", "GetEnumerator", "Invoke", "Clear", "Contains", "ContainsKey", "Append", "AppendLine", "ToArray", "ToList", "Close", "Combine", "Create", "Enter", "Exit", "GetValueOrDefault", "ConfigureAwait", "GetAwaiter", "GetResult", "Start", "Run", "Abs", "Max", "Min", "InitializeArray", "AppendLiteral", "AppendFormatted", "ToStringAndClear", "TryGetValue", "Remove", "Insert"];

    public static string Camel(string s) => string.IsNullOrEmpty(s) ? s : s.Length > 1 && s.All(c => char.IsUpper(c) || char.IsDigit(c)) ? s.ToLowerInvariant() : char.ToLowerInvariant(s[0]) + s[1..];
    public static string Pascal(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s[1..];

    static string Plural(string s) => s.EndsWith("s") || s.EndsWith("x") || s.EndsWith("ch") ? s + "es" : s.EndsWith("y") && s.Length > 1 && !"aeiou".Contains(s[^2]) ? s[..^1] + "ies" : s + "s";

    public static string ForType(TypeSig t)
    {
        t = t?.RemovePinnedAndModifiers();
        switch (t)
        {
            case null: return "value";
            case ByRefSig or PtrSig: return ForType(t.Next);
            case SZArraySig { Next: { ElementType: ElementType.U1 } }: return "data";
            case SZArraySig a: return Plural(ForType(a.Next));
            case ArraySig: return "grid";
            case GenericSig: return "item";
            case GenericInstSig g:
                string n = g.GenericType.TypeName;
                if (g.GenericArguments.Count == 1 && (n.StartsWith("List") || n.StartsWith("IEnum") || n.StartsWith("IList") || n.StartsWith("HashSet") || n.StartsWith("Queue") || n.StartsWith("ICollection") || n.StartsWith("Observable")))
                    return Plural(ForType(g.GenericArguments[0]));
                if (n.StartsWith("Nullable")) return ForType(g.GenericArguments[0]);
                if (simple.TryGetValue(n, out var known)) return known;
                if (n.StartsWith("Func") || n.StartsWith("Action")) return "callback";
                break;
        }
        string name = t.TypeName;
        int tick = name.IndexOf('`');
        if (simple.TryGetValue(name, out var s)) return s;
        if (tick > 0) name = name[..tick];
        if (name.Length > 2 && name[0] == 'I' && char.IsUpper(name[1])) name = name[1..];
        if (NameCheck.IsBroken(name) || NameCheck.IsCompilerMade(name)) return "value";
        name = Camel(name.TrimStart('_'));
        return NameCheck.IsKeyword(name) ? name + "Value" : name;
    }

    public static string Theme(TypeDef t)
    {
        var score = new Dictionary<string, int>();
        foreach (var m in t.Methods.Where(m => m.Body != null))
            foreach (var i in m.Body.Instructions)
                if (i.Operand is IMethod { DeclaringType: { } d } && d.ScopeType is TypeRef r)
                    foreach (var (p, name) in themes)
                        if (r.FullName == p || r.FullName.StartsWith(p + "."))
                        {
                            score[name] = score.GetValueOrDefault(name) + (name is "Store" or "Worker" or "ConsoleApp" ? 1 : 3);
                            break;
                        }
        return score.Count == 0 ? null : score.MaxBy(x => x.Value).Key;
    }

    public static string ForMethod(MethodDef m, Func<IField, string> fieldName)
    {
        var il = m.Body?.Instructions.Where(i => i.OpCode.Code != Code.Nop).ToList();
        var ret = m.ReturnType.RemovePinnedAndModifiers();
        bool isVoid = ret.ElementType == ElementType.Void;
        bool task = ret.TypeName.StartsWith("Task") || ret.TypeName.StartsWith("ValueTask");

        if (m.IsPinvokeImpl && m.ImplMap != null) return m.ImplMap.Name;
        if (il != null && il.Count <= 6)
        {
            var f = il.FirstOrDefault(i => i.OpCode.Code is Code.Ldfld or Code.Ldsfld or Code.Stfld or Code.Stsfld);
            if (f != null && !il.Any(i => i.Operand is IMethod { IsMethod: true }))
            {
                bool get = f.OpCode.Code is Code.Ldfld or Code.Ldsfld;
                string fn = Pascal(fieldName((IField)f.Operand).TrimStart('_'));
                if (get && !isVoid && il.Count <= 3) return (ret.ElementType == ElementType.Boolean ? "Is" : "Get") + fn;
                if (!get && isVoid && m.MethodSig.Params.Count == 1) return "Set" + fn;
            }
        }

        string best = null;
        int weight = 0;
        bool isBool = ret.ElementType == ElementType.Boolean, ui = false;
        foreach (var i in il ?? [])
        {
            if (i.Operand is not IMethod { DeclaringType: { } d } c || !c.IsMethod || d.ScopeType is TypeDef) continue;
            string owner = d.ScopeType.FullName, n = c.Name;
            if (owner.StartsWith("System.Windows.Forms.") && !owner.EndsWith("MessageBox")) ui = true;
            if (callNames.TryGetValue(owner + "." + n, out var known))
            {
                string pick = isVoid || task ? known.Does : known.Gives;
                if (pick != null && known.Weight > weight) (best, weight) = (pick, known.Weight);
                continue;
            }
            if (weight > 0 || n.StartsWith("get_") || n.StartsWith("set_") || n.StartsWith("add_") || n.StartsWith("op_") || n.StartsWith(".") || owner.StartsWith("System.String") || owner == "System.Char") continue;
            // tiny wrappers around a list are basically just that call
            if (il.Count <= 9 && n is "Add" or "Remove" or "Clear" or "Contains" or "Insert") (best, weight) = (n, 1);
            else if (!boring.Contains(n) && n.Length > 3 && !NameCheck.IsBroken(n) && !(!isBool && (n.StartsWith("Is") || n.StartsWith("Has")))) (best, weight) = (n, isVoid && ui ? 0 : 1);
        }
        if (isVoid && ui && weight < 2) return "RefreshView";
        if (task && best != null && !best.EndsWith("Async")) best += "Async";
        if (best != null) return best;

        if (ret.ToTypeDefOrRef()?.ScopeType is TypeDef own && il?.Any(i => i.OpCode.Code == Code.Newobj && (i.Operand as IMethod)?.DeclaringType == own) == true && !NameCheck.IsBroken(own.Name))
            return "Create" + own.Name;
        if (isBool) return "Check";
        if (!isVoid && il?.Any(i => i.OpCode.Code is Code.Mul or Code.Add or Code.Sub or Code.Div or Code.Rem) == true && ret.IsPrimitive) return "Calculate";
        if (!isVoid) return task ? "RunAsync" : "Get" + Pascal(ForType(ret));
        return il?.Any(i => i.OpCode.Code == Code.Stfld) == true ? "Update" : "Process";
    }
}
