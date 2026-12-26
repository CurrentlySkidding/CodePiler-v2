namespace CodePiler.Core;

public enum DeobMode { Auto, Always, Off }

public class ConvertOptions
{
    // deobfuscation
    public DeobMode Deobfuscate { get; set; } = DeobMode.Auto;
    public bool Unpack { get; set; } = true;
    public bool FixControlFlow { get; set; } = true;
    public bool DecryptStrings { get; set; } = true;
    public bool InlineProxies { get; set; } = true;
    public bool RemoveJunk { get; set; } = true;
    public bool RenameSymbols { get; set; } = true;

    // code style
    public bool BetterLocals { get; set; } = true;
    public bool CleanCode { get; set; } = true;
    public bool SplitDesigner { get; set; } = true;
    public bool FileScopedNamespaces { get; set; }
    public bool FlattenIfs { get; set; } = true;
    public bool UseTabs { get; set; }

    // project
    public string OutputFolder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "CodePiler");
    public bool OneSolution { get; set; } = true;
    public bool FoldersPerNamespace { get; set; } = true;
    public bool CopyReferences { get; set; } = true;
    public bool UseNuGet { get; set; } = true;
    public bool DecompileXaml { get; set; } = true;
    public bool VerifyBuild { get; set; }
    public bool Overwrite { get; set; }

    public ConvertOptions Clone() => (ConvertOptions)MemberwiseClone();
}
