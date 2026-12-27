using System.IO.Compression;
using CodePiler.Core.Emulation;
using dnlib.DotNet;
using dnlib.PE;

namespace CodePiler.Core.Deobfuscation;

static class Unpacker
{
    // anti tamper = method bodies are xored garbage till the module cctor fixes them up in memory.
    // so we map the exe into fake memory and let its own decryptor do the work for us
    public static ModuleDefMD UndoTamper(ModuleDefMD m, byte[] file, ILog log, CancellationToken ct)
    {
        var tamper = ObfuscatorDetector.FindTamper(m);
        if (tamper == null)
        {
            var cctor = m.GlobalType.FindStaticConstructor();
            bool hasMemPatch = cctor?.Body != null && m.GetTypes().SelectMany(t => t.Methods)
                .Any(x => x.IsPinvokeImpl && x.ImplMap?.Name == "VirtualProtect"
                    || (x.HasBody && x.Body.Instructions.Any(i => i.Operand is IMethod im && im.Name.String == "GetHINSTANCE")));
            if (!hasMemPatch) return m;
            tamper = cctor;
        }

        try
        {
            using var pe = new PEImage(file);
            var image = new byte[pe.ImageNTHeaders.OptionalHeader.SizeOfImage];
            Array.Copy(file, image, Math.Min((int)pe.ImageNTHeaders.OptionalHeader.SizeOfHeaders, file.Length));
            foreach (var s in pe.ImageSectionHeaders)
                Array.Copy(file, (int)s.PointerToRawData, image, (int)s.VirtualAddress, SectionLen(s, file, image));
            var before = (byte[])image.Clone();

            var emu = new Emulator(m, ct) { StepLimit = 2_000_000_000 };
            emu.ImageBase = emu.Mem.Map(image);
            emu.SkipModuleInit();
            emu.Call(tamper, null);
            if (image.AsSpan().SequenceEqual(before)) return m;

            var fixedUp = (byte[])file.Clone();
            foreach (var s in pe.ImageSectionHeaders)
                Array.Copy(image, (int)s.VirtualAddress, fixedUp, (int)s.PointerToRawData, SectionLen(s, file, image));

            log.Write("  anti-tamper removed, method bodies are back", LogLevel.Good);
            return ModuleDefMD.Load(fixedUp, m.Context);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.Write("  couldn't undo anti-tamper: " + ex.Message, LogLevel.Warn);
            return m;
        }
    }

    static int SectionLen(ImageSectionHeader s, byte[] file, byte[] image)
    {
        long len = s.SizeOfRawData;
        len = Math.Min(len, file.Length - s.PointerToRawData);
        return (int)Math.Max(0, Math.Min(len, image.Length - (long)s.VirtualAddress));
    }

    // exe is just a loader and the real app sits inside it encrypted
    public static ModuleDefMD UnwrapLoader(ModuleDefMD m, ILog log, CancellationToken ct, out byte[] payload)
    {
        payload = null;
        var main = m.EntryPoint as MethodDef;
        if (main?.Body == null) return m;

        bool loads = main.DeclaringType.Methods.Where(x => x.HasBody).SelectMany(x => x.Body.Instructions)
            .Any(i => i.Operand is IMethod { Name: { } n } im && im.DeclaringType?.FullName is "System.Reflection.Assembly" or "System.AppDomain" && n.String is "Load" or "LoadModule");
        if (!loads) return m;

        var emu = new Emulator(m, ct) { StepLimit = 1_500_000_000 };
        try
        {
            emu.RunModuleInit();
            emu.Call(main, null, main.MethodSig.Params.Count == 0 ? [] : [Array.Empty<string>()]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (emu.LoadedAssemblies.Count == 0)
            {
                log.Write("  looks packed but it wouldn't open: " + ex.Message, LogLevel.Warn);
                return m;
            }
        }

        foreach (var raw in emu.LoadedAssemblies.OrderByDescending(x => x.Length))
        {
            ModuleDefMD inner;
            try { inner = ModuleDefMD.Load(raw, m.Context); }
            catch { continue; }

            if (inner.Types.Count < 2) continue; // just a resource blob

            if (inner.Assembly == null)
            {
                var old = m.Assembly;
                var asm = new AssemblyDefUser(old.Name, old.Version, null, old.Culture);
                asm.Modules.Add(inner);
                foreach (var ca in old.CustomAttributes)
                    if (ca.AttributeType?.Scope is AssemblyRef) asm.CustomAttributes.Add(ca);
            }
            inner.Kind = m.Kind;
            inner.Name = m.Name;
            inner.EntryPoint ??= emu.PayloadEntry != 0 ? inner.ResolveToken(emu.PayloadEntry) as MethodDef : GuessMain(inner);
            foreach (var r in m.Resources.OfType<EmbeddedResource>())
                if (inner.Resources.Find(r.Name) == null && r.Name != "koi") inner.Resources.Add(r);

            log.Write($"  unpacked the real app out of the loader ({raw.Length / 1024} KB)", LogLevel.Good);
            payload = raw;
            return inner;
        }
        return m;
    }

    static MethodDef GuessMain(ModuleDef m)
    {
        var all = m.GetTypes().SelectMany(t => t.Methods).Where(x => x.IsStatic && x.HasBody && x.MethodSig.GenParamCount == 0).ToList();
        return all.FirstOrDefault(x => x.CustomAttributes.Any(c => c.TypeFullName is "System.STAThreadAttribute" or "System.MTAThreadAttribute"))
            ?? all.FirstOrDefault(x => x.Name == "Main");
    }

    // costura stuffs dlls into resources, pull em out so the project can reference them
    public static List<(string Name, byte[] Data)> PullCostura(ModuleDefMD m, ILog log)
    {
        var found = new List<(string, byte[])>();
        foreach (var r in m.Resources.OfType<EmbeddedResource>().ToList())
        {
            string name = r.Name;
            if (!name.StartsWith("costura", StringComparison.OrdinalIgnoreCase)) continue;
            bool packed = name.EndsWith(".compressed");
            string clean = packed ? name[..^".compressed".Length] : name;

            if (clean.EndsWith(".dll"))
            {
                try
                {
                    using Stream src = new MemoryStream(r.CreateReader().ToArray());
                    using var ms = new MemoryStream();
                    if (packed)
                    {
                        using var inflate = new DeflateStream(src, CompressionMode.Decompress);
                        inflate.CopyTo(ms);
                    }
                    else src.CopyTo(ms);

                    using var dll = ModuleDefMD.Load(ms.ToArray());
                    found.Add((dll.Assembly.Name + ".dll", ms.ToArray()));
                }
                catch { continue; }
            }
            m.Resources.Remove(r);
        }
        if (found.Count == 0) return found;

        foreach (var t in m.Types.Where(t => t.Namespace == "Costura" || t.Name.String.StartsWith("ProcessedByFody")).ToList()) m.Types.Remove(t);
        var cctor = m.GlobalType.FindStaticConstructor();
        if (cctor != null && cctor.Body.Instructions.Any(i => (i.Operand as IMethod)?.DeclaringType?.FullName == "Costura.AssemblyLoader")) m.GlobalType.Methods.Remove(cctor);
        log.Write($"  pulled {found.Count} embedded dlls out (Costura)", LogLevel.Good);
        return found;
    }

    // resource protection hides the real resources in an encrypted satellite assembly
    public static void MergeHidden(ModuleDefMD m, IEnumerable<byte[]> loaded, ILog log)
    {
        foreach (var raw in loaded)
        {
            try
            {
                var side = ModuleDefMD.Load(raw);
                if (side.Types.Count > 1) continue;
                int n = 0;
                foreach (var r in side.Resources.OfType<EmbeddedResource>())
                {
                    if (m.Resources.OfType<EmbeddedResource>().Any(x => x.Name == r.Name)) continue;
                    foreach (var dead in m.Resources.Where(x => x.Name == r.Name).ToList()) m.Resources.Remove(dead);
                    m.Resources.Add(new EmbeddedResource(r.Name, r.CreateReader().ToArray(), r.Attributes));
                    n++;
                }
                if (n > 0) log.Write($"  got {n} hidden resources back", LogLevel.Good);
            }
            catch { }
        }
    }
}
