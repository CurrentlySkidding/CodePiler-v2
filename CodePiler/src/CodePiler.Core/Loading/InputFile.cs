using System.IO.MemoryMappedFiles;
using System.Text;
using CodePiler.Core.Deobfuscation;
using dnlib.DotNet;
using ICSharpCode.Decompiler;

namespace CodePiler.Core.Loading;

public enum InputKind { Managed, Bundle, Launcher, Native, Broken }

public class InputFile
{
    public string FilePath { get; init; }
    public InputKind Kind { get; private set; }
    public string Framework { get; private set; } = "-";
    public string Obfuscator { get; private set; } = "-";
    public string Problem { get; private set; }

    // the dll that actually has code in it (apphost exes just launch it)
    public string RealPath { get; private set; }
    public string Name => Path.GetFileName(FilePath);

    public bool CanConvert => Kind is InputKind.Managed or InputKind.Bundle or InputKind.Launcher;

    public static InputFile Inspect(string path)
    {
        var f = new InputFile { FilePath = path, RealPath = path };
        try
        {
            f.Look();
        }
        catch (Exception ex)
        {
            f.Kind = InputKind.Broken;
            f.Problem = ex.Message;
        }
        return f;
    }

    void Look()
    {
        var bytes = File.ReadAllBytes(FilePath);
        if (bytes.Length < 64 || bytes[0] != 'M' || bytes[1] != 'Z') throw new BadImageFormatException("not an exe or dll");

        if (TryManaged(bytes))
        {
            Kind = InputKind.Managed;
            return;
        }
        if (Bundles.IsBundle(FilePath))
        {
            Kind = InputKind.Bundle;
            Framework = ".NET single-file";
            return;
        }

        string side = Path.ChangeExtension(FilePath, ".dll");
        if (!side.Equals(FilePath, StringComparison.OrdinalIgnoreCase) && File.Exists(side) && TryManaged(File.ReadAllBytes(side)))
        {
            Kind = InputKind.Launcher;
            RealPath = side;
            return;
        }

        Kind = InputKind.Native;
        Problem = LooksAot(bytes) ? "compiled with Native AOT, there's no C# left in it" : "native code (C/C++ or similar), not .NET";
    }

    bool TryManaged(byte[] bytes)
    {
        try
        {
            using var m = ModuleDefMD.Load(bytes);
            Framework = NiceFramework(m);
            Obfuscator = ObfuscatorDetector.Detect(m).Name;
            return true;
        }
        catch (BadImageFormatException)
        {
            return false;
        }
    }

    static string NiceFramework(ModuleDefMD m)
    {
        var tfm = m.Assembly?.CustomAttributes.Find("System.Runtime.Versioning.TargetFrameworkAttribute")?.ConstructorArguments.FirstOrDefault().Value?.ToString();
        if (tfm == null) return m.IsClr40 ? ".NET Framework 4.x" : ".NET Framework 2.0/3.5";
        var parts = tfm.Split(",Version=v");
        string ver = parts.Length > 1 ? parts[1].Split(',')[0] : "";
        int.TryParse(ver.Split('.')[0], out int major);
        return parts[0] switch
        {
            ".NETCoreApp" => (major < 5 ? ".NET Core " : ".NET ") + ver,
            ".NETFramework" => ".NET Framework " + ver,
            ".NETStandard" => ".NET Standard " + ver,
            _ => tfm
        };
    }

    static bool LooksAot(byte[] b) => b.AsSpan().IndexOf(Encoding.ASCII.GetBytes("DotNetRuntimeDebugHeader")) >= 0;
}

static class Bundles
{
    public static unsafe bool IsBundle(string path)
    {
        using var map = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
        using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        return SingleFileBundle.IsBundle(view, out _);
    }

    // spits the bundle into a folder and hands back the main dll
    public static string Unpack(string path, string into, CancellationToken ct)
    {
        using var map = MemoryMappedFile.CreateFromFile(path, FileMode.Open, null, 0, MemoryMappedFileAccess.Read);
        using var view = map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
        if (!SingleFileBundle.IsBundle(view, out long at)) throw new BadImageFormatException("not a bundle");
        var manifest = SingleFileBundle.ReadManifest(view, at);

        Directory.CreateDirectory(into);
        string rootDir = Path.GetFullPath(into) + Path.DirectorySeparatorChar;
        foreach (var e in manifest.Entries)
        {
            ct.ThrowIfCancellationRequested();
            string to = Path.GetFullPath(Path.Combine(into, e.RelativePath));
            if (!to.StartsWith(rootDir, StringComparison.OrdinalIgnoreCase)) continue; // nice try

            Directory.CreateDirectory(Path.GetDirectoryName(to));
            using var src = map.CreateViewStream(e.Offset, e.CompressedSize == 0 ? e.Size : e.CompressedSize, MemoryMappedFileAccess.Read);
            using var dst = File.Create(to);
            if (e.CompressedSize == 0) src.CopyTo(dst);
            else
            {
                using var inflate = new System.IO.Compression.DeflateStream(src, System.IO.Compression.CompressionMode.Decompress);
                inflate.CopyTo(dst);
            }
        }

        // main dll is whichever one the runtimeconfig is named after
        var cfg = manifest.Entries.FirstOrDefault(e => e.RelativePath.EndsWith(".runtimeconfig.json"));
        string name = cfg.RelativePath != null ? cfg.RelativePath[..^".runtimeconfig.json".Length] : Path.GetFileNameWithoutExtension(path);
        string main = Path.Combine(into, name + ".dll");
        return File.Exists(main) ? main : throw new FileNotFoundException("bundle has no main dll?");
    }
}
