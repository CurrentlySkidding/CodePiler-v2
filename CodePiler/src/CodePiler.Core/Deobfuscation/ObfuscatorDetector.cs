using dnlib.DotNet;
using dnlib.DotNet.Emit;

namespace CodePiler.Core.Deobfuscation;

public record Detection(bool Obfuscated, string Name, bool ShortNames)
{
    public static readonly Detection Clean = new(false, "None", false);
}

public static class ObfuscatorDetector
{
    static readonly (string Marker, string Name)[] markers =
    [
        ("ConfusedByAttribute", "ConfuserEx"), ("ConfuserVersion", "ConfuserEx"), ("DotfuscatorAttribute", "Dotfuscator"),
        ("SmartAssembly.Attributes.PoweredByAttribute", "SmartAssembly"), ("PoweredByAttribute", "SmartAssembly"),
        ("YanoAttribute", "Yano"), ("CryptoObfuscator.ProtectedWithCryptoObfuscatorAttribute", "Crypto Obfuscator"),
        ("BabelObfuscatorAttribute", "Babel"), ("BabelAttribute", "Babel"), ("ObfuscatedByGoliath", "Goliath"),
        ("ObfuscatedByAgileDotNetAttribute", "Agile.NET"), ("SecureTeam.Attributes.ObfuscatedByAgileDotNetAttribute", "Agile.NET"),
        ("ObfuscatedByCliSecureAttribute", "CliSecure"), ("NineRays.Obfuscator.SoftwareWatermarkAttribute", "Spices.NET"),
        ("EMyPID_8234_", "MaxtoCode"), ("ZYXDNGuarder", "DNGuard"), ("Reactor", ".NET Reactor"), ("Eziriz", ".NET Reactor"),
        ("BitMonoAttribute", "BitMono"), ("BitMono", "BitMono")
    ];

    public static bool IsMarker(string typeName) => markers.Any(m => typeName == m.Marker || typeName.EndsWith("." + m.Marker));

    public static Detection Detect(ModuleDefMD m)
    {
        bool shorty = NameCheck.ShortRatio(m) > 0.35;
        string who = null;

        foreach (var ca in m.CustomAttributes.Concat(m.Assembly?.CustomAttributes ?? Enumerable.Empty<CustomAttribute>()))
            foreach (var (marker, name) in markers)
                if (ca.TypeFullName == marker || ca.TypeFullName.EndsWith("." + marker)) who ??= name;
        foreach (var t in m.Types)
            foreach (var (marker, name) in markers)
                if (t.FullName == marker || t.Name == marker) who ??= name;

        if (m.Types.Any(t => t.Name.String.StartsWith("<PrivateImplementationDetails>{") && t.Methods.Count > 3)) who ??= "Obfuscar";
        if (HasTamper(m)) who ??= "ConfuserEx";
        if (who != null) return new(true, who, shorty);

        int bad = 0, total = 0, flat = 0, withBody = 0;
        foreach (var t in m.GetTypes())
        {
            if (t.IsGlobalModuleType || NameCheck.IsCompilerMade(t.Name)) continue;
            total++;
            if (NameCheck.IsBroken(t.Name) || NameCheck.IsMashed(t.Name)) bad++;
            foreach (var x in t.Methods)
            {
                total++;
                if (NameCheck.IsBroken(x.Name.String.Split('.').Last()) && !x.IsConstructor && !x.HasOverrides) bad++;
                if (x.Body == null) continue;
                withBody++;
                if (ControlFlowCleaner.LooksFlattened(x)) flat++;
            }
        }
        if (total > 0 && bad > 2 && (double)bad / total > 0.08) return new(true, "Unknown (renamed)", shorty);
        if (shorty) return new(true, "Unknown (renamed)", true);
        if (withBody > 0 && (flat > 3 || (double)flat / withBody > 0.15)) return new(true, "Unknown (control flow)", false);
        return Detection.Clean;
    }

    internal static bool HasTamper(ModuleDef m) => FindTamper(m) != null;

    internal static MethodDef FindTamper(ModuleDef m)
    {
        var cctor = m.GlobalType.FindStaticConstructor();
        if (cctor?.Body == null) return null;
        foreach (var i in cctor.Body.Instructions)
        {
            if (i.OpCode.Code != Code.Call || i.Operand is not MethodDef { Body: { } b } callee) continue;
            var calls = b.Instructions.Select(x => (x.Operand as IMethod)?.Name.String).ToHashSet();
            if (calls.Contains("GetHINSTANCE") && b.Instructions.Any(x => x.Operand is MethodDef { IsPinvokeImpl: true })) return callee;
        }
        return null;
    }
}
