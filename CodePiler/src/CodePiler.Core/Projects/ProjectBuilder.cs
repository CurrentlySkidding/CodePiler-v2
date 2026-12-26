using ICSharpCode.BamlDecompiler;
using ICSharpCode.Decompiler;
using ICSharpCode.Decompiler.CSharp;
using ICSharpCode.Decompiler.CSharp.ProjectDecompiler;
using ICSharpCode.Decompiler.Metadata;
using ICSharpCode.Decompiler.TypeSystem;

namespace CodePiler.Core.Projects;

class ProjectBuilder : WholeProjectDecompiler
{
    readonly ConvertOptions opt;
    readonly ILog log;
    readonly MetadataFile file;
    BamlDecompilerTypeSystem bamlTypes;

    public ProjectBuilder(ConvertOptions opt, ILog log, UniversalAssemblyResolver resolver, IProjectFileWriter writer, MetadataFile file)
        : base(MakeSettings(opt), resolver, writer, resolver, null)
    {
        this.opt = opt;
        this.log = log;
        this.file = file;
    }

    static DecompilerSettings MakeSettings(ConvertOptions opt)
    {
        var s = new DecompilerSettings(LanguageVersion.Latest)
        {
            ThrowOnAssemblyResolveErrors = false,
            UseSdkStyleProjectFormat = true,
            UseNestedDirectoriesForNamespaces = opt.FoldersPerNamespace,
            FileScopedNamespaces = opt.FileScopedNamespaces,
            RemoveDeadCode = true,
            RemoveDeadStores = true,
            AlwaysUseBraces = true,
            UsePrimaryConstructorSyntaxForNonRecordTypes = false,
            ShowXmlDocumentation = true,
            SeparateLocalVariableDeclarations = false,
            UseDebugSymbols = true,
            NullableReferenceTypes = false,
            QueryExpressions = false
        };
        s.CSharpFormattingOptions.IndentationString = opt.UseTabs ? "\t" : "    ";
        s.CSharpFormattingOptions.IndentSwitchBody = true;
        s.CSharpFormattingOptions.MinimumBlankLinesBetweenFields = 0;
        return s;
    }

    protected override CSharpDecompiler CreateDecompiler(DecompilerTypeSystem ts)
    {
        var d = base.CreateDecompiler(ts);
        if (opt.BetterLocals) d.ILTransforms.Add(new NiceLocals());
        return d;
    }

    protected override IEnumerable<ProjectItemInfo> WriteResourceToFile(string fileName, string resourceName, Stream entryStream)
    {
        if (!opt.DecompileXaml || !fileName.EndsWith(".baml", StringComparison.OrdinalIgnoreCase)) return base.WriteResourceToFile(fileName, resourceName, entryStream);

        var copy = new MemoryStream();
        entryStream.CopyTo(copy);
        copy.Position = 0;
        try
        {
            bamlTypes ??= new BamlDecompilerTypeSystem(file, AssemblyResolver);
            var res = new XamlDecompiler(bamlTypes, new BamlDecompilerSettings()).Decompile(copy);
            string to = Path.ChangeExtension(fileName, ".xaml");
            var type = res.TypeName is { } n ? bamlTypes.MainModule.GetTypeDefinition(n.TopLevelTypeName) : null;

            // baml paths are all lowercase, steal the casing from the class
            if (type != null && Path.GetFileNameWithoutExtension(to).Equals(type.Name, StringComparison.OrdinalIgnoreCase))
                to = Path.Combine(FixCase(Path.GetDirectoryName(to) ?? "", type.Namespace), type.Name + ".xaml");

            string full = Path.Combine(TargetDirectory, to);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            FixFolders(to);
            res.Xaml.Save(full);

            var item = new ProjectItemInfo(type != null && IsApplicationDefinition(type, file) ? "ApplicationDefinition" : "Page", to);
            if (type != null)
            {
                var part = new PartialTypeInfo(type) { CompanionFileName = to.Replace('\\', '/') };
                foreach (var m in res.GeneratedMembers) part.AddDeclaredMember(m);
                item.PartialTypes = [part];
            }
            return [item];
        }
        catch (Exception ex)
        {
            log.Write($"  xaml {fileName} didn't work out: {ex.Message}", LogLevel.Warn);
            copy.Position = 0;
            return base.WriteResourceToFile(fileName, resourceName, copy);
        }
    }

    // ilspy already made the folder in lowercase by now
    void FixFolders(string to)
    {
        string at = TargetDirectory;
        foreach (var part in to.Split('/', '\\')[..^1])
        {
            string now = Directory.GetDirectories(at, part).FirstOrDefault();
            at = Path.Combine(at, part);
            if (now != null && Path.GetFileName(now) != part) Directory.Move(now, at);
        }
    }

    static string FixCase(string dir, string ns)
    {
        var parts = ns.Split('.');
        return string.Join(Path.DirectorySeparatorChar, dir.Split('/', '\\').Select(d => parts.LastOrDefault(p => p.Equals(d, StringComparison.OrdinalIgnoreCase)) ?? d));
    }
}
