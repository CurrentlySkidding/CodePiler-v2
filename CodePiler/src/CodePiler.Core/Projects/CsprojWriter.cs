using System.Text.Json;
using System.Xml.Linq;
using ICSharpCode.Decompiler.CSharp.ProjectDecompiler;
using ICSharpCode.Decompiler.Metadata;

namespace CodePiler.Core.Projects;

class CsprojWriter(ConvertOptions opt, ILog log, string sourcePath, string projectDir, IReadOnlyDictionary<string, string> siblings, IReadOnlyDictionary<string, string> extraDlls) : ProjectFileWriterSdkStyle, IProjectFileWriter
{
    static readonly HashSet<string> implied = ["mscorlib", "netstandard", "System.Runtime", "System.Private.CoreLib", "WindowsBase", "PresentationCore", "PresentationFramework", "System.Xaml", "System.Windows.Forms", "UIAutomationProvider", "UIAutomationTypes", "ReachFramework", "WindowsFormsIntegration"];

    public new void Write(TextWriter target, IProjectInfoProvider project, IEnumerable<ProjectItemInfo> files, MetadataFile module)
    {
        string rootNs = RootNamespace(module);
        var items = Tidy(files.ToList(), rootNs);
        var refs = module.AssemblyReferences.Select(r => r.Name).ToHashSet();
        string tfm = GetTargetFrameworkMoniker(module, project);
        bool modern = tfm.StartsWith("net") && tfm.Contains('.');
        bool core = modern || tfm.StartsWith("netcoreapp");
        bool forms = refs.Contains("System.Windows.Forms");
        bool wpf = refs.Contains("PresentationFramework");
        bool web = core && refs.Any(r => r.StartsWith("Microsoft.AspNetCore"));
        if ((forms || wpf) && modern && !tfm.StartsWith("netstandard") && !tfm.Contains("-windows")) tfm += "-windows";

        var props = new XElement("PropertyGroup");
        void Prop(string n, object v) => props.Add(new XElement(n, v));

        var headers = (module as PEFile)?.Reader.PEHeaders;
        bool exe = headers?.IsDll == false;
        bool gui = headers?.PEHeader?.Subsystem == System.Reflection.PortableExecutable.Subsystem.WindowsGui;
        if (exe) Prop("OutputType", gui ? "WinExe" : "Exe");
        Prop("TargetFramework", tfm);
        Prop("AssemblyName", module.Name);
        Prop("RootNamespace", rootNs);
        if (forms) Prop("UseWindowsForms", "true");
        if (wpf) Prop("UseWPF", "true");
        Prop("LangVersion", "latest");
        Prop("AllowUnsafeBlocks", "true");
        Prop("GenerateAssemblyInfo", "false");
        Prop("EmbeddedResourceUseDependentUponConvention", "true");

        var machine = headers?.CoffHeader.Machine;
        if (machine == System.Reflection.PortableExecutable.Machine.Amd64) Prop("PlatformTarget", "x64");
        else if (machine == System.Reflection.PortableExecutable.Machine.I386 && module.CorHeader?.Flags.HasFlag(System.Reflection.PortableExecutable.CorFlags.Requires32Bit) == true)
        {
            if (module.CorHeader.Flags.HasFlag(System.Reflection.PortableExecutable.CorFlags.Prefers32Bit)) Prop("Prefer32Bit", "true");
            else Prop("PlatformTarget", "x86");
        }

        foreach (var i in items)
        {
            if (i.ItemType == "ApplicationIcon") Prop("ApplicationIcon", i.FileName);
            if (i.ItemType == "ApplicationManifest") Prop("ApplicationManifest", i.FileName);
        }

        var binary = !core && !tfm.StartsWith("netstandard") && items.Any(i => i.FileName.EndsWith(".resx") && HasBlobs(Path.Combine(projectDir, i.FileName)));
        if (binary) Prop("GenerateResourceUsePreserializedResources", "true");

        var root = new XElement("Project", new XAttribute("Sdk", web ? "Microsoft.NET.Sdk.Web" : "Microsoft.NET.Sdk"), props);

        var packs = new XElement("ItemGroup");
        var dlls = new XElement("ItemGroup");
        var projs = new XElement("ItemGroup");
        if (binary) packs.Add(new XElement("PackageReference", new XAttribute("Include", "System.Resources.Extensions"), new XAttribute("Version", "8.0.0")));

        var nuget = opt.UseNuGet ? ReadDeps(sourcePath) : new();
        foreach (var r in module.AssemblyReferences.OrderBy(r => r.Name, StringComparer.Ordinal))
        {
            if (implied.Contains(r.Name)) continue;
            if (siblings.TryGetValue(r.Name, out var other))
            {
                projs.Add(new XElement("ProjectReference", new XAttribute("Include", other)));
                continue;
            }
            if (nuget.TryGetValue(r.Name, out var pack))
            {
                if (!packs.Elements().Any(e => e.Attribute("Include")?.Value == pack.Id))
                    packs.Add(new XElement("PackageReference", new XAttribute("Include", pack.Id), new XAttribute("Version", pack.Version)));
                continue;
            }

            string local = extraDlls.GetValueOrDefault(r.Name) ?? Beside(r.Name);
            if (local != null)
            {
                string hint = local;
                if (opt.CopyReferences)
                {
                    Directory.CreateDirectory(Path.Combine(projectDir, "libs"));
                    hint = Path.Combine("libs", Path.GetFileName(local));
                    File.Copy(local, Path.Combine(projectDir, hint), true);
                }
                dlls.Add(new XElement("Reference", new XAttribute("Include", r.Name), new XElement("HintPath", hint)));
                continue;
            }
            if (core || tfm.StartsWith("netstandard"))
            {
                if (project.AssemblyResolver.Resolve(r) == null) log.Write($"  can't find {r.Name}, you'll have to add that reference yourself", LogLevel.Warn);
                continue;
            }
            dlls.Add(new XElement("Reference", new XAttribute("Include", r.Name)));
        }

        var stuff = new XElement("ItemGroup");
        foreach (var i in items)
        {
            string type = i.ItemType, name = i.FileName;
            // sdk globs already grab these
            if (type is "Compile" or "ApplicationIcon" or "ApplicationManifest" or "Page") continue;
            if (type == "ApplicationDefinition" && name.Equals("App.xaml", StringComparison.OrdinalIgnoreCase)) continue;
            if (type == "None" && name.EndsWith("app.config", StringComparison.OrdinalIgnoreCase)) continue;

            var extra = (i.AdditionalProperties ?? []).Select(p => new XElement(p.Key, p.Value)).ToArray();
            bool resx = name.EndsWith(".resx", StringComparison.OrdinalIgnoreCase);
            if (resx && extra.Length == 0) continue;
            if (type == "ApplicationDefinition") stuff.Add(new XElement("Page", new XAttribute("Remove", name)));
            stuff.Add(new XElement(type, new XAttribute(resx ? "Update" : "Include", name), extra));
        }

        foreach (var g in new[] { packs, projs, dlls, stuff })
            if (g.HasElements) root.Add(g);

        // little breathing room between groups
        var text = root.ToString().Replace("\r\n", "\n");
        text = text.Replace("  <PropertyGroup>", "\n  <PropertyGroup>").Replace("  <ItemGroup>", "\n  <ItemGroup>").Replace("\n</Project>", "\n\n</Project>");
        target.Write(text.Replace("\n", Environment.NewLine) + Environment.NewLine);
    }

    // App/App/App/Form1.cs looks dumb, pull everything up a level and park resx next to its form
    List<ProjectItemInfo> Tidy(List<ProjectItemInfo> items, string rootNs)
    {
        char sep = Path.DirectorySeparatorChar;
        string prefix = rootNs.Replace('.', sep) + sep;
        var code = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var i in items.Where(i => i.FileName.EndsWith(".cs"))) code[Path.ChangeExtension(i.FileName, null).Replace(sep, '.')] = i.FileName;

        for (int n = 0; n < items.Count; n++)
        {
            var i = items[n];
            string to = i.FileName;
            if (to.EndsWith(".resx") && code.TryGetValue(Path.ChangeExtension(to, null).Replace(sep, '.'), out var owner)) to = Path.ChangeExtension(owner, ".resx");
            if (to.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) to = to[prefix.Length..];
            if (to == i.FileName || File.Exists(Path.Combine(projectDir, to))) continue;

            string full = Path.Combine(projectDir, to);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.Move(Path.Combine(projectDir, i.FileName), full);
            i.FileName = to;
            items[n] = i;
        }

        foreach (var d in Directory.GetDirectories(projectDir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
            if (!Directory.EnumerateFileSystemEntries(d).Any()) Directory.Delete(d);
        return items;
    }

    static string RootNamespace(MetadataFile module)
    {
        var md = module.Metadata;
        var top = md.TypeDefinitions.Select(h => md.GetTypeDefinition(h)).Select(t => md.GetString(t.Namespace)).Where(n => n != "" && !n.StartsWith("System.") && !n.StartsWith("Microsoft."))
            .GroupBy(n => n).OrderByDescending(g => g.Count()).ThenBy(g => g.Key.Length).Select(g => g.Key).ToList();
        string asm = module.Name;
        if (top.Contains(asm) || top.Count == 0) return asm.Replace(' ', '_').Replace('-', '_');
        // X.Forms, X.Models -> X
        var first = top[0].Split('.')[0];
        return top.All(n => n.Split('.')[0] == first) ? top.MinBy(n => n.Length) : top[0];
    }

    static bool HasBlobs(string resx)
    {
        try { return File.ReadAllText(resx).Contains("mimetype=\"application/x-microsoft.net.object"); }
        catch (IOException) { return false; }
    }

    string Beside(string name)
    {
        string dir = Path.GetDirectoryName(sourcePath);
        foreach (var ext in new[] { ".dll", ".exe" })
        {
            string p = Path.Combine(dir, name + ext);
            if (File.Exists(p)) return p;
        }
        return null;
    }

    // deps.json knows exactly which package every dll came from
    static Dictionary<string, (string Id, string Version)> ReadDeps(string path)
    {
        var map = new Dictionary<string, (string, string)>(StringComparer.OrdinalIgnoreCase);
        string file = Path.ChangeExtension(path, ".deps.json");
        if (!File.Exists(file)) return map;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var libs = doc.RootElement.GetProperty("libraries");
            foreach (var target in doc.RootElement.GetProperty("targets").EnumerateObject())
                foreach (var lib in target.Value.EnumerateObject())
                {
                    if (!libs.TryGetProperty(lib.Name, out var info) || info.GetProperty("type").GetString() != "package") continue;
                    var bits = lib.Name.Split('/');
                    if (bits.Length != 2 || bits[0].StartsWith("runtimepack.")) continue;
                    foreach (var kind in new[] { "runtime", "runtimeTargets" })
                        if (lib.Value.TryGetProperty(kind, out var dlls))
                            foreach (var d in dlls.EnumerateObject()) map[Path.GetFileNameWithoutExtension(d.Name)] = (bits[0], bits[1]);
                }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException) { }
        return map;
    }
}
