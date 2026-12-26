using System.ComponentModel;
using System.Diagnostics;
using CodePiler.Core;
using CodePiler.Core.Loading;

namespace CodePiler;

public partial class MainForm : Form, ILog
{
    readonly AppSettings settings = AppSettings.Load();
    readonly string[] startFiles;
    CancellationTokenSource cts;
    string lastSolution;
    bool closeAfter;

    public MainForm(string[] args)
    {
        InitializeComponent();
        startFiles = args;
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        toolStrip.Renderer = new FlatRenderer();
        txtOutput.Text = settings.Options.OutputFolder;
    }

    bool Busy => cts != null;

    async void MainForm_Shown(object sender, EventArgs e)
    {
        CenterHint();
        if (startFiles.Length > 0) await AddFiles(startFiles);
    }

    // ---- file list

    async void btnAdd_Click(object sender, EventArgs e)
    {
        using var dlg = new OpenFileDialog
        {
            Filter = "Programs and libraries (*.exe;*.dll)|*.exe;*.dll|All files (*.*)|*.*",
            Multiselect = true,
            InitialDirectory = settings.LastFolder
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        settings.LastFolder = Path.GetDirectoryName(dlg.FileName);
        await AddFiles(dlg.FileNames);
    }

    async void btnAddFolder_Click(object sender, EventArgs e)
    {
        using var dlg = new FolderBrowserDialog { InitialDirectory = settings.LastFolder };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        settings.LastFolder = dlg.SelectedPath;
        await AddFiles([dlg.SelectedPath]);
    }

    async Task AddFiles(IEnumerable<string> paths)
    {
        if (Busy) return;
        var have = lvFiles.Items.Cast<ListViewItem>().Select(i => ((InputFile)i.Tag).FilePath).ToHashSet(StringComparer.OrdinalIgnoreCase);

        lblStatus.Text = "Checking files...";
        UseWaitCursor = true;
        List<InputFile> found;
        int skipped = 0;
        try
        {
            found = await Task.Run(() =>
            {
                var list = new List<InputFile>();
                foreach (var p in paths)
                {
                    bool folder = Directory.Exists(p);
                    foreach (var f in folder ? ScanFolder(p) : [Path.GetFullPath(p)])
                    {
                        if (!have.Add(f)) continue;
                        var input = InputFile.Inspect(f);
                        // dont flood the list with native junk when a whole folder gets dropped in
                        if (folder && !input.CanConvert) skipped++;
                        else list.Add(input);
                    }
                }
                // Foo.exe + Foo.dll is the same app, one is enough
                var launched = list.Where(x => x.Kind == InputKind.Launcher).Select(x => x.RealPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
                list.RemoveAll(x => x.Kind == InputKind.Managed && launched.Contains(x.FilePath));
                return list;
            });
        }
        finally { UseWaitCursor = false; }

        lvFiles.BeginUpdate();
        foreach (var f in found)
        {
            var item = new ListViewItem([f.Name, f.Framework, f.Obfuscator, f.CanConvert ? "Ready" : "Can't convert: " + f.Problem]) { Tag = f, ToolTipText = f.FilePath };
            if (!f.CanConvert) item.ForeColor = SystemColors.GrayText;
            lvFiles.Items.Add(item);
        }
        lvFiles.EndUpdate();

        UpdateButtons();
        lblStatus.Text = skipped > 0 ? $"{Count(lvFiles.Items.Count)} in the list, skipped {skipped} that aren't .NET" : lvFiles.Items.Count == 0 ? "Nothing to add there" : Count(lvFiles.Items.Count) + " in the list";
        if (settings.AutoConvert && found.Any(f => f.CanConvert)) await Convert();
    }

    static string[] ScanFolder(string dir)
    {
        var o = new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true };
        return Directory.GetFiles(dir, "*.*", o).Where(IsBinary).Select(Path.GetFullPath).ToArray();
    }

    static bool IsBinary(string f) => Path.GetExtension(f).ToLowerInvariant() is ".exe" or ".dll";
    static string Count(int n) => n == 1 ? "1 file" : n + " files";

    void btnRemove_Click(object sender, EventArgs e)
    {
        if (Busy) return;
        foreach (ListViewItem i in lvFiles.SelectedItems) i.Remove();
        UpdateButtons();
    }

    void btnClear_Click(object sender, EventArgs e)
    {
        lvFiles.Items.Clear();
        UpdateButtons();
        lblStatus.Text = "Ready";
    }

    void lvFiles_SelectedIndexChanged(object sender, EventArgs e) => UpdateButtons();

    void lvFiles_DragEnter(object sender, DragEventArgs e) =>
        e.Effect = !Busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;

    async void lvFiles_DragDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) await AddFiles(files);
    }

    void lvFiles_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Delete) btnRemove_Click(sender, e);
        else if (e.KeyData == (Keys.Control | Keys.A))
            foreach (ListViewItem i in lvFiles.Items) i.Selected = true;
    }

    void lvFiles_Resize(object sender, EventArgs e)
    {
        CenterHint();
        int rest = lvFiles.ClientSize.Width - colName.Width - colFramework.Width - colObfuscator.Width;
        colStatus.Width = Math.Max(LogicalToDeviceUnits(140), rest);
    }

    void CenterHint() => lblDrop.Location = new Point(lvFiles.Left + (lvFiles.Width - lblDrop.Width) / 2, lvFiles.Top + (lvFiles.Height - lblDrop.Height) / 2);

    void menuFiles_Opening(object sender, CancelEventArgs e)
    {
        e.Cancel = lvFiles.SelectedItems.Count == 0;
        miRemove.Enabled = !Busy;
    }

    void miShowInFolder_Click(object sender, EventArgs e)
    {
        if (lvFiles.SelectedItems.Count > 0) Process.Start("explorer.exe", $"/select,\"{((InputFile)lvFiles.SelectedItems[0].Tag).FilePath}\"");
    }

    void UpdateButtons()
    {
        bool any = lvFiles.Items.Count > 0;
        lblDrop.Visible = !any;
        btnAdd.Enabled = btnAddFolder.Enabled = btnSettings.Enabled = txtOutput.Enabled = btnBrowse.Enabled = !Busy;
        btnRemove.Enabled = !Busy && lvFiles.SelectedItems.Count > 0;
        btnClear.Enabled = !Busy && any;
        btnConvert.Text = Busy ? "&Cancel" : "&Convert";
        btnConvert.Enabled = Busy ? !cts.IsCancellationRequested : lvFiles.Items.Cast<ListViewItem>().Any(i => ((InputFile)i.Tag).CanConvert);
        AcceptButton = btnConvert;
    }

    // ---- the actual converting

    async void btnConvert_Click(object sender, EventArgs e)
    {
        if (Busy)
        {
            cts.Cancel();
            lblStatus.Text = "Stopping...";
            UpdateButtons();
            return;
        }
        await Convert();
    }

    async Task Convert()
    {
        string folder = txtOutput.Text.Trim();
        try
        {
            folder = Path.GetFullPath(folder);
            Directory.CreateDirectory(folder);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            MessageBox.Show(this, "Can't use that output folder:\n\n" + ex.Message, "Code-Piler", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            txtOutput.Focus();
            return;
        }
        settings.Options.OutputFolder = txtOutput.Text = folder;
        settings.Save();

        cts = new CancellationTokenSource();
        rtbLog.Clear();
        tvFiles.Nodes.Clear();
        rtbCode.Clear();
        tabs.SelectedTab = tabLog;
        btnOpenFolder.Visible = btnOpenSolution.Visible = false;
        progress.Value = 0;
        progress.Visible = true;
        UpdateButtons();

        var files = lvFiles.Items.Cast<ListViewItem>().Select(i => (InputFile)i.Tag).ToList();
        var conv = new Converter(settings.Options, this);
        conv.StatusChanged += (f, s) => Ui(() => SetStatus(f, s));
        try
        {
            ShowResult(await conv.RunAsync(files, cts.Token));
        }
        catch (OperationCanceledException)
        {
            Write("cancelled", LogLevel.Warn);
            lblStatus.Text = "Cancelled";
            foreach (ListViewItem i in lvFiles.Items)
                if (i.SubItems[3].Text == "Working...") i.SubItems[3].Text = "Cancelled";
        }
        catch (Exception ex)
        {
            Write(ex.Message, LogLevel.Error);
            lblStatus.Text = "Something went wrong, check the log";
        }
        finally
        {
            cts.Dispose();
            cts = null;
            progress.Visible = false;
            UpdateButtons();
            if (closeAfter) Close();
        }
    }

    void ShowResult(ConvertResult res)
    {
        int ok = res.Files.Count(f => f.Ok), bad = res.Files.Count - ok;
        string text = $"Converted {Count(ok)}" + (bad > 0 ? $", {bad} didn't work" : "");
        if (res.Build != null) text += res.Build.Ok ? ", builds clean" : $", {res.Build.Errors.Count} build errors";
        lblStatus.Text = text;
        if (res.Solutions.Count == 0) return;

        lastSolution = res.Solutions[0];
        btnOpenFolder.Visible = true;
        btnOpenSolution.Visible = res.Solutions.Count == 1;
        FillTree(res.Solutions);
        if (settings.OpenWhenDone && !closeAfter) btnOpenFolder_Click(null, null);
    }

    void SetStatus(InputFile f, string s)
    {
        var item = lvFiles.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Tag == f);
        if (item != null) item.SubItems[3].Text = s;
    }

    void Ui(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        if (InvokeRequired) BeginInvoke(a);
        else a();
    }

    public void Write(string text, LogLevel level = LogLevel.Info) => Ui(() =>
    {
        rtbLog.SelectionStart = rtbLog.TextLength;
        rtbLog.SelectionColor = level switch
        {
            LogLevel.Good => Color.FromArgb(16, 124, 16),
            LogLevel.Warn => Color.FromArgb(157, 93, 0),
            LogLevel.Error => Color.FromArgb(196, 43, 28),
            _ => Color.Black
        };
        rtbLog.AppendText(text + "\n");
        rtbLog.ScrollToCaret();
    });

    public void Progress(int percent, string what) => Ui(() =>
    {
        progress.Value = Math.Clamp(percent, 0, 100);
        if (Busy && !cts.IsCancellationRequested) lblStatus.Text = what;
    });

    // ---- output browser

    void FillTree(List<string> solutions)
    {
        tvFiles.BeginUpdate();
        foreach (var sln in solutions)
        {
            var root = tvFiles.Nodes.Add(Path.GetFileName(sln));
            root.Tag = sln;
            AddDir(root, Path.GetDirectoryName(sln), sln);
            root.Expand();
            foreach (TreeNode n in root.Nodes) n.Expand();
        }
        tvFiles.EndUpdate();
    }

    static void AddDir(TreeNode parent, string dir, string skip)
    {
        foreach (var d in Directory.GetDirectories(dir).Where(d => Path.GetFileName(d) is not ("bin" or "obj"))) AddDir(parent.Nodes.Add(Path.GetFileName(d)), d, skip);
        foreach (var f in Directory.GetFiles(dir))
            if (f != skip && Path.GetFileName(f) != ".codepiler") parent.Nodes.Add(Path.GetFileName(f)).Tag = f;
    }

    void tvFiles_AfterSelect(object sender, TreeViewEventArgs e)
    {
        if (e.Node.Tag is not string path) return;
        string ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is not (".cs" or ".csproj" or ".sln" or ".xaml" or ".resx" or ".config" or ".json" or ".xml" or ".txt" or ".manifest"))
        {
            rtbCode.Text = "(no preview for this one, double click to open it)";
            return;
        }
        try
        {
            string text = File.ReadAllText(path);
            if (text.Length > 2_000_000) text = text[..2_000_000] + "\n... too big, open the file for the rest";
            CodeColors.Show(rtbCode, text, ext == ".cs");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { rtbCode.Text = ex.Message; }
    }

    void tvFiles_NodeMouseDoubleClick(object sender, TreeNodeMouseClickEventArgs e)
    {
        // never run anything that came out of the target, just show it
        if (e.Node.Tag is string path) Process.Start("explorer.exe", $"/select,\"{path}\"");
    }

    void btnOpenFolder_Click(object sender, EventArgs e) => Process.Start("explorer.exe", $"\"{Path.GetDirectoryName(lastSolution)}\"");

    void btnOpenSolution_Click(object sender, EventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(lastSolution) { UseShellExecute = true }); }
        catch (Win32Exception ex) { MessageBox.Show(this, "Couldn't open the solution:\n\n" + ex.Message, "Code-Piler", MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    // ---- misc

    void btnBrowse_Click(object sender, EventArgs e)
    {
        using var dlg = new FolderBrowserDialog { InitialDirectory = txtOutput.Text };
        if (dlg.ShowDialog(this) == DialogResult.OK) txtOutput.Text = dlg.SelectedPath;
    }

    void btnSettings_Click(object sender, EventArgs e)
    {
        using var dlg = new SettingsForm(settings);
        if (dlg.ShowDialog(this) == DialogResult.OK) settings.Save();
    }

    void MainForm_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.KeyData == (Keys.Control | Keys.O) && !Busy) btnAdd_Click(sender, e);
    }

    void MainForm_FormClosing(object sender, FormClosingEventArgs e)
    {
        if (Busy)
        {
            // let it clean up its temp stuff first
            e.Cancel = true;
            closeAfter = true;
            cts.Cancel();
            return;
        }
        settings.Options.OutputFolder = txtOutput.Text.Trim() is { Length: > 0 } t ? t : new ConvertOptions().OutputFolder;
        settings.Save();
    }

    // stock toolstrip gradient looks like 2006
    class FlatRenderer : ToolStripSystemRenderer
    {
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Color.FromArgb(225, 225, 225));
            e.Graphics.DrawLine(pen, 0, e.ToolStrip.Height - 1, e.ToolStrip.Width, e.ToolStrip.Height - 1);
        }
    }
}
