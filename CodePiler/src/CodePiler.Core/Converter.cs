using System.Diagnostics;
using System.Text;
using CodePiler.Core.Cleanup;
using CodePiler.Core.Deobfuscation;
using CodePiler.Core.Loading;
using CodePiler.Core.Projects;
using ICSharpCode.Decompiler.Metadata;
using System.Reflection.PortableExecutable;

namespace CodePiler.Core;

public record FileResult(InputFile File, bool Ok, string Message, string ProjectPath = null, int SourceFiles = 0);

public class ConvertResult
{
    public List<string> Solutions { get; } = new();
    public List<FileResult> Files { get; } = new();
    public BuildResult Build { get; set; }
}

public class Converter(ConvertOptions options, ILog log)
{
    readonly ConvertOptions opt = options.Clone();

    public event Action<InputFile, string> StatusChanged;

    public async Task<ConvertResult> RunAsync(IReadOnlyList<InputFile> inputs, CancellationToken ct)
    {
        var result = new ConvertResult();
        var good = new List<InputFile>();
        foreach (var f in inputs)
        {
            if (f.CanConvert) good.Add(f);
            else
            {
                log.Write($"{f.Name}: skipped, {f.Problem}", LogLevel.Warn);
                result.Files.Add(new(f, false, f.Problem));
                StatusChanged?.Invoke(f, "Skipped");
            }
        }
        if (good.Count == 0) return result;

        string temp = Path.Combine(Path.GetTempPath(), "CodePiler", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var groups = opt.OneSolution && good.Count > 1 ? [good] : good.Select(g => new List<InputFile> { g }).ToList();
            int done = 0;
            foreach (var g in groups) done = await Task.Run(() => DoGroup(g, temp, result, done, good.Count, ct), ct);

            if (opt.VerifyBuild)
            {
                var errors = new List<string>();
                bool ok = true;
                foreach (var sln in result.Solutions)
                {
                    log.Progress(98, "Building " + Path.GetFileName(sln));
                    log.Write($"building {Path.GetFileName(sln)} to see if it compiles...");
                    var b = await BuildChecker.Build(sln, ct);
                    ok &= b.Ok;
                    errors.AddRange(b.Errors);
                    if (b.Ok) log.Write("  it builds!", LogLevel.Good);
                    else
                    {
                        log.Write($"  {b.Errors.Count} build errors, needs some fixing by hand:", LogLevel.Warn);
                        foreach (var e in b.Errors.Take(25)) log.Write("    " + e, LogLevel.Warn);
                        if (b.Errors.Count > 25) log.Write($"    ...and {b.Errors.Count - 25} more", LogLevel.Warn);
                    }
                }
                result.Build = new(ok, errors);
            }
        }
        finally
        {
            try { Directory.Delete(temp, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        log.Progress(100, "Done");
        return result;
    }

    record Job(InputFile File, string Source, string Name, string Dir);

    int DoGroup(List<InputFile> group, string temp, ConvertResult result, int done, int total, CancellationToken ct)
    {
        string slnName = SafeName(Path.GetFileNameWithoutExtension(group[0].RealPath));
        string slnDir = PickFolder(Path.GetFullPath(Path.Combine(opt.OutputFolder, slnName)));

        var jobs = new List<Job>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in group)
        {
            string src = f.RealPath;
            if (f.Kind == InputKind.Bundle)
            {
                log.Write($"{f.Name}: single-file app, unpacking the bundle");
                try { src = Bundles.Unpack(f.FilePath, Path.Combine(temp, "b" + jobs.Count), ct); }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Fail(f, ex, result);
                    done++;
                    continue;
                }
            }
            string name = SafeName(Path.GetFileNameWithoutExtension(src)), basic = name;
            for (int i = 2; !names.Add(name); i++) name = basic + i;
            jobs.Add(new(f, src, name, Path.Combine(slnDir, name)));
        }

        // so projects in the same batch reference each other and not the dlls
        var siblings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var j in jobs) siblings.TryAdd(Path.GetFileNameWithoutExtension(j.Source), $"..\\{j.Name}\\{j.Name}.csproj");

        var projects = new List<SolutionProject>();
        foreach (var j in jobs)
        {
            ct.ThrowIfCancellationRequested();
            log.Progress(done * 97 / total, j.File.Name);
            StatusChanged?.Invoke(j.File, "Working...");
            try
            {
                var sib = siblings.Where(s => s.Value != $"..\\{j.Name}\\{j.Name}.csproj").ToDictionary(s => s.Key, s => s.Value, StringComparer.OrdinalIgnoreCase);
                int files = DoOne(j, temp, sib, ct);
                projects.Add(new(j.Name, $"{j.Name}\\{j.Name}.csproj", Guid.NewGuid()));
                result.Files.Add(new(j.File, true, $"{files} files", Path.Combine(j.Dir, j.Name + ".csproj"), files));
                StatusChanged?.Invoke(j.File, $"Done, {files} files");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Fail(j.File, ex, result);
            }
            done++;
        }

        if (projects.Count > 0)
        {
            string sln = Path.Combine(slnDir, slnName + ".sln");
            SolutionWriter.Write(sln, projects);
            result.Solutions.Add(sln);
            log.Write($"saved {sln}", LogLevel.Good);
        }
        return done;
    }

    void Fail(InputFile f, Exception ex, ConvertResult result)
    {
        var real = ex is AggregateException a ? a.Flatten().InnerException : ex;
        log.Write($"{f.Name}: failed, {real.Message}", LogLevel.Error);
        result.Files.Add(new(f, false, real.Message));
        StatusChanged?.Invoke(f, "Failed");
    }

    int DoOne(Job j, string temp, Dictionary<string, string> siblings, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        log.Write($"{j.File.Name}:");

        var deob = new Deobfuscator(opt, log).Run(j.Source, File.ReadAllBytes(j.Source), ct);

        var extra = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string extraDir = Path.Combine(temp, "x_" + j.Name);
        foreach (var (name, data) in deob.Embedded)
        {
            Directory.CreateDirectory(extraDir);
            string p = Path.Combine(extraDir, SafeName(name));
            File.WriteAllBytes(p, data);
            extra[Path.GetFileNameWithoutExtension(name)] = p;
        }

        // pretend its still sitting in the original folder so references resolve
        using var pe = new PEFile(j.Source, new MemoryStream(deob.Data), PEStreamOptions.PrefetchEntireImage);
        string tfm = pe.Metadata.DetectTargetFrameworkId(j.Source);
        var resolver = new UniversalAssemblyResolver(j.Source, false, tfm, pe.DetectRuntimePack(), PEStreamOptions.PrefetchEntireImage);
        resolver.AddSearchDirectory(Path.GetDirectoryName(j.Source));
        if (extra.Count > 0) resolver.AddSearchDirectory(extraDir);

        Directory.CreateDirectory(j.Dir);
        var writer = new CsprojWriter(opt, log, j.Source, j.Dir, siblings, extra);
        var builder = new ProjectBuilder(opt, log, resolver, writer, pe);
        string proj = Path.Combine(j.Dir, j.Name + ".csproj");
        using (var w = new StreamWriter(proj, false, new UTF8Encoding(false))) builder.DecompileProject(pe, j.Dir, w, ct);

        int bad = builder.Errors.Count;
        if (bad > 0) log.Write($"  {bad} members wouldn't decompile, left notes in the code", LogLevel.Warn);

        var sources = Directory.GetFiles(j.Dir, "*.cs", SearchOption.AllDirectories);
        Parallel.ForEach(sources, new ParallelOptions { CancellationToken = ct }, Polish);

        int count = Directory.GetFiles(j.Dir, "*.cs", SearchOption.AllDirectories).Length;
        log.Write($"  {count} source files in {clock.Elapsed.TotalSeconds:0.0}s", LogLevel.Good);
        return count;
    }

    void Polish(string path)
    {
        string code = File.ReadAllText(path);
        try
        {
            string neu = opt.CleanCode ? new Polisher(opt).Clean(code) : code;
            if (opt.SplitDesigner && DesignerSplitter.Split(neu) is { } parts)
            {
                neu = parts.Main;
                File.WriteAllText(Path.ChangeExtension(path, ".Designer.cs"), parts.Designer);
            }
            if (neu != code) File.WriteAllText(path, neu);
        }
        catch (Exception ex) when (ex is not (IOException or UnauthorizedAccessException))
        {
            log.Write($"  cleanup choked on {Path.GetFileName(path)}, kept the raw version ({ex.Message})", LogLevel.Warn);
        }
    }

    // never wipe a folder we didnt make
    string PickFolder(string want)
    {
        if (!Directory.Exists(want) || !Directory.EnumerateFileSystemEntries(want).Any()) return Mark(want);
        if (opt.Overwrite && File.Exists(Path.Combine(want, ".codepiler")))
        {
            Directory.Delete(want, true);
            return Mark(want);
        }
        for (int i = 2; ; i++)
            if (!Directory.Exists($"{want} ({i})")) return Mark($"{want} ({i})");
    }

    static string Mark(string dir)
    {
        Directory.CreateDirectory(dir);
        string tag = Path.Combine(dir, ".codepiler");
        File.WriteAllText(tag, "made by Code-Piler, this folder gets replaced if you convert the same file again" + Environment.NewLine);
        File.SetAttributes(tag, FileAttributes.Hidden);
        return dir;
    }

    static string SafeName(string s)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) s = s.Replace(c, '_');
        return s.Trim(' ', '.') is { Length: > 0 } ok ? ok : "Project";
    }
}
