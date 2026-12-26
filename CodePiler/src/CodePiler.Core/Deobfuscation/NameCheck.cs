using System.Text.RegularExpressions;
using dnlib.DotNet;

namespace CodePiler.Core.Deobfuscation;

static partial class NameCheck
{
    static readonly HashSet<string> keywords =
    [
        "abstract", "as", "base", "bool", "break", "byte", "case", "catch", "char", "checked", "class", "const", "continue", "decimal", "default",
        "delegate", "do", "double", "else", "enum", "event", "explicit", "extern", "false", "finally", "fixed", "float", "for", "foreach", "goto",
        "if", "implicit", "in", "int", "interface", "internal", "is", "lock", "long", "namespace", "new", "null", "object", "operator", "out",
        "override", "params", "private", "protected", "public", "readonly", "ref", "return", "sbyte", "sealed", "short", "sizeof", "stackalloc",
        "static", "string", "struct", "switch", "this", "throw", "true", "try", "typeof", "uint", "ulong", "unchecked", "unsafe", "ushort",
        "using", "virtual", "void", "volatile", "while"
    ];

    public static bool IsKeyword(string s) => keywords.Contains(s);

    [GeneratedRegex(@"^[\p{L}_][\p{L}\p{Nd}_]*(`\d+)?$")]
    private static partial Regex Ident();

    // <>c, <Main>d__0, <Name>k__BackingField and friends
    [GeneratedRegex(@"^<[\w\.<>,\[\]`|\-=$ ]*>[\w$<>|\.`{}=\-]*$")]
    private static partial Regex Generated();

    public static bool IsCompilerMade(string s) => Generated().IsMatch(s) || s.StartsWith("$") || s.StartsWith("__StaticArray");

    public static bool IsBroken(string s)
    {
        if (string.IsNullOrEmpty(s)) return true;
        if (IsCompilerMade(s)) return false;
        if (!Ident().IsMatch(s) || IsKeyword(s)) return true;
        // cyrillic app is fine, zero width spam is not
        return s.Any(c => c is >= '\u2000' and <= '\u206F' or >= '\uE000' and <= '\uFFFF');
    }

    public static bool IsShort(string s) => s.Length <= 2 && s.All(char.IsAsciiLetter) || s.Length == 1;

    public static bool IsMashed(string s)
    {
        s = s.TrimStart('_');
        int tick = s.IndexOf('`');
        if (tick > 0) s = s[..tick];
        if (s.Length < 10 || s.Contains('_')) return false;
        if (s.Any(c => c > 127)) return false;

        // real names go PascalCase, keyboard mash flips case every other letter
        int flips = 0, vowels = 0, letters = 0, digits = 0;
        for (int i = 0; i < s.Length; i++)
        {
            if (char.IsDigit(s[i])) digits++;
            else letters++;
            if ("aeiouyAEIOUY".Contains(s[i])) vowels++;
            if (i > 0 && char.IsLower(s[i - 1]) && !char.IsLower(s[i])) flips++;
        }
        if (letters == 0) return true;
        double v = (double)vowels / letters;
        return (double)flips / s.Length > 0.21 && v < 0.33 || v < 0.13 || (double)digits / s.Length > 0.35 && flips > 2;
    }

    public static bool IsBad(string s, bool shortIsBad)
    {
        if (IsBroken(s)) return true;
        if (IsCompilerMade(s)) return false;
        return shortIsBad && IsShort(s) || IsMashed(s);
    }

    // share of names that are 1-2 letters. over ~35% somebody ran an obfuscator
    public static double ShortRatio(ModuleDef m)
    {
        int all = 0, tiny = 0;
        foreach (var t in m.GetTypes())
        {
            if (t.IsGlobalModuleType || IsCompilerMade(t.Name)) continue;
            Count(t.Name);
            foreach (var x in t.Methods)
                if (!x.IsConstructor && !x.IsSpecialName && !x.IsVirtual && !IsCompilerMade(x.Name)) Count(x.Name);
            foreach (var f in t.Fields)
                if (!f.IsSpecialName && !IsCompilerMade(f.Name)) Count(f.Name);
        }
        return all < 4 ? 0 : (double)tiny / all;

        void Count(string n)
        {
            all++;
            if (IsShort(n)) tiny++;
        }
    }
}
