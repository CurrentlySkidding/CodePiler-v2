using CodePiler.Core;

namespace CodePiler;

public partial class SettingsForm : Form
{
    readonly AppSettings settings;

    public SettingsForm(AppSettings settings)
    {
        InitializeComponent();
        this.settings = settings;
        Fill(settings.Options, settings.AutoConvert, settings.OpenWhenDone);
    }

    void Fill(ConvertOptions o, bool auto, bool open)
    {
        chkAutoConvert.Checked = auto;
        chkOpenWhenDone.Checked = open;
        chkOneSolution.Checked = o.OneSolution;
        chkFolders.Checked = o.FoldersPerNamespace;
        chkOverwrite.Checked = o.Overwrite;
        chkNuGet.Checked = o.UseNuGet;
        chkCopyRefs.Checked = o.CopyReferences;
        chkXaml.Checked = o.DecompileXaml;
        chkVerify.Checked = o.VerifyBuild;

        cboMode.SelectedIndex = (int)o.Deobfuscate;
        chkUnpack.Checked = o.Unpack;
        chkFlow.Checked = o.FixControlFlow;
        chkStrings.Checked = o.DecryptStrings;
        chkProxies.Checked = o.InlineProxies;
        chkJunk.Checked = o.RemoveJunk;
        chkRename.Checked = o.RenameSymbols;

        chkLocals.Checked = o.BetterLocals;
        chkClean.Checked = o.CleanCode;
        chkFlatten.Checked = o.FlattenIfs;
        chkDesigner.Checked = o.SplitDesigner;
        chkFileScoped.Checked = o.FileScopedNamespaces;
        cboIndent.SelectedIndex = o.UseTabs ? 1 : 0;
        UpdateEnabled();
    }

    void btnOk_Click(object sender, EventArgs e)
    {
        settings.AutoConvert = chkAutoConvert.Checked;
        settings.OpenWhenDone = chkOpenWhenDone.Checked;

        var o = settings.Options;
        o.OneSolution = chkOneSolution.Checked;
        o.FoldersPerNamespace = chkFolders.Checked;
        o.Overwrite = chkOverwrite.Checked;
        o.UseNuGet = chkNuGet.Checked;
        o.CopyReferences = chkCopyRefs.Checked;
        o.DecompileXaml = chkXaml.Checked;
        o.VerifyBuild = chkVerify.Checked;

        o.Deobfuscate = (DeobMode)cboMode.SelectedIndex;
        o.Unpack = chkUnpack.Checked;
        o.FixControlFlow = chkFlow.Checked;
        o.DecryptStrings = chkStrings.Checked;
        o.InlineProxies = chkProxies.Checked;
        o.RemoveJunk = chkJunk.Checked;
        o.RenameSymbols = chkRename.Checked;

        o.BetterLocals = chkLocals.Checked;
        o.CleanCode = chkClean.Checked;
        o.FlattenIfs = chkFlatten.Checked;
        o.SplitDesigner = chkDesigner.Checked;
        o.FileScopedNamespaces = chkFileScoped.Checked;
        o.UseTabs = cboIndent.SelectedIndex == 1;
    }

    void btnDefaults_Click(object sender, EventArgs e)
    {
        var fresh = new AppSettings();
        Fill(fresh.Options, fresh.AutoConvert, fresh.OpenWhenDone);
    }

    void UpdateEnabled(object sender = null, EventArgs e = null)
    {
        bool deob = cboMode.SelectedIndex != (int)DeobMode.Off;
        foreach (var c in new[] { chkFlow, chkStrings, chkProxies, chkJunk, chkRename }) c.Enabled = deob;
        chkFlatten.Enabled = chkClean.Checked;
    }
}
