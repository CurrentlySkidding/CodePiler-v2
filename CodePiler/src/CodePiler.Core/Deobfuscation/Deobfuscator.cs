using CodePiler.Core.Emulation;
using dnlib.DotNet;
using dnlib.DotNet.Writer;

namespace CodePiler.Core.Deobfuscation;

public class DeobResult
{
    public byte[] Data;
    public Detection Found;
    public bool Changed;
    public List<(string Name, byte[] Data)> Embedded = new();
}

public class Deobfuscator(ConvertOptions opt, ILog log)
{
    public DeobResult Run(string path, byte[] file, CancellationToken ct)
    {
        var ctx = ModuleDef.CreateModuleContext();
        if (ctx.AssemblyResolver is AssemblyResolver ar) ar.PreSearchPaths.Add(Path.GetDirectoryName(Path.GetFullPath(path)));
        var m = ModuleDefMD.Load(file, ctx);
        m.Location = path;

        var res = new DeobResult { Data = file, Found = ObfuscatorDetector.Detect(m) };
        if (opt.Unpack)
        {
            res.Embedded = Unpacker.PullCostura(m, log);
            res.Changed = res.Embedded.Count > 0;
        }
        if (opt.Deobfuscate == DeobMode.Off || opt.Deobfuscate == DeobMode.Auto && !res.Found.Obfuscated)
        {
            if (res.Changed) res.Data = Save(m);
            return res;
        }

        res.Changed = true;
        log.Write($"  obfuscator: {res.Found.Name}", res.Found.Obfuscated ? LogLevel.Warn : LogLevel.Info);

        if (opt.Unpack)
        {
            m = Unpacker.UndoTamper(m, file, log, ct);
            m = Unpacker.UnwrapLoader(m, log, ct, out var inner);
            if (inner != null)
            {
                // onion time, the inner one can have its own protections
                m = Unpacker.UndoTamper(m, inner, log, ct);
                var again = ObfuscatorDetector.Detect(m);
                res.Found = res.Found with { ShortNames = again.ShortNames };
            }
        }
        m.Location = path;

        bool dirty = res.Found.Obfuscated;
        int flow = opt.FixControlFlow ? FixFlow(m, dirty, ct) : 0;
        if (flow > 0) log.Write($"  untangled control flow in {flow} methods", LogLevel.Good);

        // decrypters like hiding behind proxies so those go first
        if (opt.InlineProxies && dirty)
        {
            int n = ProxyInliner.Run(m, res.Found.ShortNames);
            if (n > 0) log.Write($"  inlined {n} proxy calls", LogLevel.Good);
        }

        var emu = new Emulator(m, ct);
        var dead = new HashSet<MethodDef>();
        if (opt.DecryptStrings)
        {
            var dec = new ConstantDecrypter(m, dirty, emu, ct);
            dec.Run();
            if (opt.FixControlFlow)
            {
                // real numbers showed up, go again
                FixFlow(m, dirty, ct);
                dec.Run();
            }
            dead.UnionWith(dec.Used);
            if (dec.Count > 0) log.Write($"  decrypted {dec.Count} strings/constants", LogLevel.Good);
            if (dec.Fails.Count > 0) log.Write($"  {dec.Fails.Count} constants wouldn't decrypt ({dec.Fails[0]})", LogLevel.Warn);
            if (dirty)
            {
                if (emu.LoadedAssemblies.Count == 0 && dec.Count == 0) Quiet(emu.RunModuleInit);
                Unpacker.MergeHidden(m, emu.LoadedAssemblies, log);
            }
        }

        // reverse-VM: recover DynamicMethod-hidden bodies and devirtualize bytecode VMs
        var vm = new VmRecoverer(m, emu, log, ct);
        vm.Run();
        dead.UnionWith(vm.Used);
        if (vm.BodiesRecovered > 0)
        {
            if (opt.FixControlFlow) FixFlow(m, dirty, ct);
            if (opt.InlineProxies && dirty) ProxyInliner.Run(m, res.Found.ShortNames);
            if (opt.DecryptStrings)
            {
                var dec2 = new ConstantDecrypter(m, dirty, emu, ct);
                dec2.Run();
                dead.UnionWith(dec2.Used);
                if (dec2.Count > 0) log.Write($"  decrypted {dec2.Count} strings/constants in recovered bodies", LogLevel.Good);
            }
        }
        if (opt.RemoveJunk && dirty)
        {
            int n = JunkRemover.Run(m, dead);
            if (n > 0) log.Write($"  threw out {n} bits of obfuscator junk", LogLevel.Good);
        }
        if (opt.RenameSymbols)
        {
            int n = new Renamer(m, res.Found.ShortNames).Run();
            if (n > 0) log.Write($"  gave {n} things a readable name", LogLevel.Good);
        }

        res.Data = Save(m);
        return res;
    }

    static void Quiet(Action a)
    {
        try { a(); }
        catch (Exception ex) when (ex is not OperationCanceledException) { }
    }

    int FixFlow(ModuleDefMD m, bool dirty, CancellationToken ct)
    {
        int n = 0;
        foreach (var t in m.GetTypes())
            foreach (var x in t.Methods)
            {
                ct.ThrowIfCancellationRequested();
                if (x.Body == null || !dirty && !ControlFlowCleaner.LooksFlattened(x)) continue;
                try
                {
                    if (ControlFlowCleaner.Clean(x, dirty)) n++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    log.Write($"  control flow in {x.DeclaringType.Name}.{x.Name} is cursed: {ex.Message}", LogLevel.Warn);
                }
            }
        return n;
    }

    static byte[] Save(ModuleDefMD m)
    {
        var ms = new MemoryStream();
        var o = new ModuleWriterOptions(m) { Logger = DummyLogger.NoThrowInstance };
        o.Cor20HeaderOptions.Flags = m.Cor20HeaderFlags & ~dnlib.DotNet.MD.ComImageFlags.StrongNameSigned | dnlib.DotNet.MD.ComImageFlags.ILOnly;
        m.Write(ms, o);
        return ms.ToArray();
    }
}
