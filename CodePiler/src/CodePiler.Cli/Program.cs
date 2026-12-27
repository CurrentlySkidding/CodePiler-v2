using CodePiler.Core;
using CodePiler.Core.Deobfuscation;

internal sealed class CliLog : ILog
{
    public void Write(string msg, LogLevel lvl = LogLevel.Info) => Console.WriteLine($"[{lvl}] {msg}");
    public void Progress(int pct, string msg) { }
}

internal static class Program
{
    private static int Main(string[] args)
    {
        if (args.Length == 0 || args[0] is "-h" or "--help")
        {
            Console.WriteLine("Usage: CodePiler.Cli <input.dll|exe> [output.dll|exe] [--no-rename] [--auto]");
            return args.Length == 0 ? 1 : 0;
        }

        bool rename = !args.Contains("--no-rename");
        var mode = args.Contains("--auto") ? DeobMode.Auto : DeobMode.Always;
        var positional = args.Where(a => !a.StartsWith("--")).ToArray();
        if (positional.Length == 0)
        {
            Console.Error.WriteLine("Missing input assembly path.");
            return 1;
        }

        string inPath = Path.GetFullPath(positional[0]);
        if (!File.Exists(inPath))
        {
            Console.Error.WriteLine($"File not found: {inPath}");
            return 1;
        }

        string outPath = positional.Length > 1
            ? Path.GetFullPath(positional[1])
            : Path.Combine(
                Path.GetDirectoryName(inPath)!,
                $"{Path.GetFileNameWithoutExtension(inPath)}-deob{Path.GetExtension(inPath)}");

        var dir = Path.GetDirectoryName(outPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var opt = new ConvertOptions { RenameSymbols = rename, Deobfuscate = mode };
        var deob = new Deobfuscator(opt, new CliLog());
        var res = deob.Run(inPath, File.ReadAllBytes(inPath), CancellationToken.None);
        File.WriteAllBytes(outPath, res.Data);
        Console.WriteLine($"Wrote {outPath} (changed={res.Changed}, detected={res.Found.Name})");
        return 0;
    }
}
