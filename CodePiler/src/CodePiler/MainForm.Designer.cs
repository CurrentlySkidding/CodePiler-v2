namespace CodePiler
{
    partial class MainForm
    {
        private System.ComponentModel.IContainer components = null;

        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        private void InitializeComponent()
        {
            components = new System.ComponentModel.Container();
            toolStrip = new System.Windows.Forms.ToolStrip();
            btnAdd = new System.Windows.Forms.ToolStripButton();
            btnAddFolder = new System.Windows.Forms.ToolStripButton();
            sep1 = new System.Windows.Forms.ToolStripSeparator();
            btnRemove = new System.Windows.Forms.ToolStripButton();
            btnClear = new System.Windows.Forms.ToolStripButton();
            btnSettings = new System.Windows.Forms.ToolStripButton();
            pnlOutput = new System.Windows.Forms.TableLayoutPanel();
            lblOutput = new System.Windows.Forms.Label();
            txtOutput = new System.Windows.Forms.TextBox();
            btnBrowse = new System.Windows.Forms.Button();
            btnConvert = new System.Windows.Forms.Button();
            split = new System.Windows.Forms.SplitContainer();
            lvFiles = new System.Windows.Forms.ListView();
            colName = new System.Windows.Forms.ColumnHeader();
            colFramework = new System.Windows.Forms.ColumnHeader();
            colObfuscator = new System.Windows.Forms.ColumnHeader();
            colStatus = new System.Windows.Forms.ColumnHeader();
            menuFiles = new System.Windows.Forms.ContextMenuStrip(components);
            miShowInFolder = new System.Windows.Forms.ToolStripMenuItem();
            miRemove = new System.Windows.Forms.ToolStripMenuItem();
            lblDrop = new System.Windows.Forms.Label();
            tabs = new System.Windows.Forms.TabControl();
            tabLog = new System.Windows.Forms.TabPage();
            rtbLog = new System.Windows.Forms.RichTextBox();
            tabCode = new System.Windows.Forms.TabPage();
            splitCode = new System.Windows.Forms.SplitContainer();
            tvFiles = new System.Windows.Forms.TreeView();
            rtbCode = new System.Windows.Forms.RichTextBox();
            statusStrip = new System.Windows.Forms.StatusStrip();
            lblStatus = new System.Windows.Forms.ToolStripStatusLabel();
            progress = new System.Windows.Forms.ToolStripProgressBar();
            btnOpenSolution = new System.Windows.Forms.ToolStripStatusLabel();
            btnOpenFolder = new System.Windows.Forms.ToolStripStatusLabel();
            toolStrip.SuspendLayout();
            pnlOutput.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)split).BeginInit();
            split.Panel1.SuspendLayout();
            split.Panel2.SuspendLayout();
            split.SuspendLayout();
            menuFiles.SuspendLayout();
            tabs.SuspendLayout();
            tabLog.SuspendLayout();
            tabCode.SuspendLayout();
            ((System.ComponentModel.ISupportInitialize)splitCode).BeginInit();
            splitCode.Panel1.SuspendLayout();
            splitCode.Panel2.SuspendLayout();
            splitCode.SuspendLayout();
            statusStrip.SuspendLayout();
            SuspendLayout();
            // 
            // toolStrip
            // 
            toolStrip.BackColor = System.Drawing.Color.White;
            toolStrip.GripStyle = System.Windows.Forms.ToolStripGripStyle.Hidden;
            toolStrip.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { btnAdd, btnAddFolder, sep1, btnRemove, btnClear, btnSettings });
            toolStrip.Location = new System.Drawing.Point(0, 0);
            toolStrip.Name = "toolStrip";
            toolStrip.Padding = new System.Windows.Forms.Padding(8, 4, 8, 4);
            toolStrip.Size = new System.Drawing.Size(934, 31);
            toolStrip.TabIndex = 0;
            // 
            // btnAdd
            // 
            btnAdd.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
            btnAdd.Name = "btnAdd";
            btnAdd.Padding = new System.Windows.Forms.Padding(4, 0, 4, 0);
            btnAdd.Text = "Add Files...";
            btnAdd.ToolTipText = "Add .exe or .dll files (Ctrl+O)";
            btnAdd.Click += btnAdd_Click;
            // 
            // btnAddFolder
            // 
            btnAddFolder.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
            btnAddFolder.Name = "btnAddFolder";
            btnAddFolder.Padding = new System.Windows.Forms.Padding(4, 0, 4, 0);
            btnAddFolder.Text = "Add Folder...";
            btnAddFolder.ToolTipText = "Add every .NET exe and dll in a folder";
            btnAddFolder.Click += btnAddFolder_Click;
            // 
            // sep1
            // 
            sep1.Name = "sep1";
            // 
            // btnRemove
            // 
            btnRemove.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
            btnRemove.Enabled = false;
            btnRemove.Name = "btnRemove";
            btnRemove.Padding = new System.Windows.Forms.Padding(4, 0, 4, 0);
            btnRemove.Text = "Remove";
            btnRemove.ToolTipText = "Remove selected files from the list (Del)";
            btnRemove.Click += btnRemove_Click;
            // 
            // btnClear
            // 
            btnClear.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
            btnClear.Enabled = false;
            btnClear.Name = "btnClear";
            btnClear.Padding = new System.Windows.Forms.Padding(4, 0, 4, 0);
            btnClear.Text = "Clear";
            btnClear.ToolTipText = "Empty the list";
            btnClear.Click += btnClear_Click;
            // 
            // btnSettings
            // 
            btnSettings.Alignment = System.Windows.Forms.ToolStripItemAlignment.Right;
            btnSettings.DisplayStyle = System.Windows.Forms.ToolStripItemDisplayStyle.Text;
            btnSettings.Name = "btnSettings";
            btnSettings.Padding = new System.Windows.Forms.Padding(4, 0, 4, 0);
            btnSettings.Text = "Settings...";
            btnSettings.ToolTipText = "Change how files get converted";
            btnSettings.Click += btnSettings_Click;
            // 
            // pnlOutput
            // 
            pnlOutput.AutoSize = true;
            pnlOutput.ColumnCount = 4;
            pnlOutput.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            pnlOutput.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            pnlOutput.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            pnlOutput.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            pnlOutput.Controls.Add(lblOutput, 0, 0);
            pnlOutput.Controls.Add(txtOutput, 1, 0);
            pnlOutput.Controls.Add(btnBrowse, 2, 0);
            pnlOutput.Controls.Add(btnConvert, 3, 0);
            pnlOutput.Dock = System.Windows.Forms.DockStyle.Bottom;
            pnlOutput.Location = new System.Drawing.Point(0, 541);
            pnlOutput.Name = "pnlOutput";
            pnlOutput.Padding = new System.Windows.Forms.Padding(9, 8, 9, 8);
            pnlOutput.RowCount = 1;
            pnlOutput.RowStyles.Add(new System.Windows.Forms.RowStyle());
            pnlOutput.Size = new System.Drawing.Size(934, 48);
            pnlOutput.TabIndex = 2;
            // 
            // lblOutput
            // 
            lblOutput.Anchor = System.Windows.Forms.AnchorStyles.Left;
            lblOutput.AutoSize = true;
            lblOutput.Name = "lblOutput";
            lblOutput.TabIndex = 0;
            lblOutput.Text = "&Output folder:";
            // 
            // txtOutput
            // 
            txtOutput.Anchor = System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
            txtOutput.Name = "txtOutput";
            txtOutput.Size = new System.Drawing.Size(600, 23);
            txtOutput.TabIndex = 1;
            // 
            // btnBrowse
            // 
            btnBrowse.Anchor = System.Windows.Forms.AnchorStyles.Left;
            btnBrowse.AutoSize = true;
            btnBrowse.Name = "btnBrowse";
            btnBrowse.Size = new System.Drawing.Size(80, 27);
            btnBrowse.TabIndex = 2;
            btnBrowse.Text = "&Browse...";
            btnBrowse.UseVisualStyleBackColor = true;
            btnBrowse.Click += btnBrowse_Click;
            // 
            // btnConvert
            // 
            btnConvert.Anchor = System.Windows.Forms.AnchorStyles.Left;
            btnConvert.AutoSize = true;
            btnConvert.Enabled = false;
            btnConvert.Name = "btnConvert";
            btnConvert.Size = new System.Drawing.Size(110, 27);
            btnConvert.TabIndex = 3;
            btnConvert.Text = "&Convert";
            btnConvert.UseVisualStyleBackColor = true;
            btnConvert.Click += btnConvert_Click;
            // 
            // split
            // 
            split.Dock = System.Windows.Forms.DockStyle.Fill;
            split.Location = new System.Drawing.Point(0, 31);
            split.Name = "split";
            split.Orientation = System.Windows.Forms.Orientation.Horizontal;
            // 
            // split.Panel1
            // 
            split.Panel1.Controls.Add(lblDrop);
            split.Panel1.Controls.Add(lvFiles);
            split.Panel1.Padding = new System.Windows.Forms.Padding(12, 6, 12, 0);
            split.Panel1MinSize = 100;
            // 
            // split.Panel2
            // 
            split.Panel2.Controls.Add(tabs);
            split.Panel2.Padding = new System.Windows.Forms.Padding(12, 4, 12, 0);
            split.Panel2MinSize = 100;
            split.Size = new System.Drawing.Size(934, 510);
            split.SplitterDistance = 200;
            split.SplitterWidth = 6;
            split.TabIndex = 1;
            // 
            // lvFiles
            // 
            lvFiles.AllowDrop = true;
            lvFiles.Columns.AddRange(new System.Windows.Forms.ColumnHeader[] { colName, colFramework, colObfuscator, colStatus });
            lvFiles.ContextMenuStrip = menuFiles;
            lvFiles.Dock = System.Windows.Forms.DockStyle.Fill;
            lvFiles.FullRowSelect = true;
            lvFiles.Name = "lvFiles";
            lvFiles.ShowItemToolTips = true;
            lvFiles.TabIndex = 0;
            lvFiles.UseCompatibleStateImageBehavior = false;
            lvFiles.View = System.Windows.Forms.View.Details;
            lvFiles.SelectedIndexChanged += lvFiles_SelectedIndexChanged;
            lvFiles.DragDrop += lvFiles_DragDrop;
            lvFiles.DragEnter += lvFiles_DragEnter;
            lvFiles.KeyDown += lvFiles_KeyDown;
            lvFiles.Resize += lvFiles_Resize;
            // 
            // colName
            // 
            colName.Text = "File";
            colName.Width = 270;
            // 
            // colFramework
            // 
            colFramework.Text = "Framework";
            colFramework.Width = 160;
            // 
            // colObfuscator
            // 
            colObfuscator.Text = "Obfuscator";
            colObfuscator.Width = 160;
            // 
            // colStatus
            // 
            colStatus.Text = "Status";
            colStatus.Width = 300;
            // 
            // menuFiles
            // 
            menuFiles.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { miShowInFolder, miRemove });
            menuFiles.Name = "menuFiles";
            menuFiles.Opening += menuFiles_Opening;
            // 
            // miShowInFolder
            // 
            miShowInFolder.Name = "miShowInFolder";
            miShowInFolder.Text = "Show in Explorer";
            miShowInFolder.Click += miShowInFolder_Click;
            // 
            // miRemove
            // 
            miRemove.Name = "miRemove";
            miRemove.Text = "Remove";
            miRemove.Click += btnRemove_Click;
            // 
            // lblDrop
            // 
            lblDrop.Anchor = System.Windows.Forms.AnchorStyles.None;
            lblDrop.AutoSize = true;
            lblDrop.BackColor = System.Drawing.Color.White;
            lblDrop.ForeColor = System.Drawing.SystemColors.GrayText;
            lblDrop.Location = new System.Drawing.Point(355, 95);
            lblDrop.Name = "lblDrop";
            lblDrop.TabIndex = 1;
            lblDrop.Text = "Drop .exe or .dll files here to turn them into Visual Studio projects";
            lblDrop.TextAlign = System.Drawing.ContentAlignment.MiddleCenter;
            // 
            // tabs
            // 
            tabs.Controls.Add(tabLog);
            tabs.Controls.Add(tabCode);
            tabs.Dock = System.Windows.Forms.DockStyle.Fill;
            tabs.Name = "tabs";
            tabs.SelectedIndex = 0;
            tabs.TabIndex = 0;
            // 
            // tabLog
            // 
            tabLog.Controls.Add(rtbLog);
            tabLog.Name = "tabLog";
            tabLog.Padding = new System.Windows.Forms.Padding(3);
            tabLog.Text = "Log";
            tabLog.UseVisualStyleBackColor = true;
            // 
            // rtbLog
            // 
            rtbLog.BackColor = System.Drawing.Color.White;
            rtbLog.BorderStyle = System.Windows.Forms.BorderStyle.None;
            rtbLog.DetectUrls = false;
            rtbLog.Dock = System.Windows.Forms.DockStyle.Fill;
            rtbLog.Font = new System.Drawing.Font("Consolas", 9.5F);
            rtbLog.HideSelection = false;
            rtbLog.Name = "rtbLog";
            rtbLog.ReadOnly = true;
            rtbLog.TabIndex = 0;
            rtbLog.Text = "";
            rtbLog.WordWrap = false;
            // 
            // tabCode
            // 
            tabCode.Controls.Add(splitCode);
            tabCode.Name = "tabCode";
            tabCode.Padding = new System.Windows.Forms.Padding(3);
            tabCode.Text = "Output";
            tabCode.UseVisualStyleBackColor = true;
            // 
            // splitCode
            // 
            splitCode.Dock = System.Windows.Forms.DockStyle.Fill;
            splitCode.FixedPanel = System.Windows.Forms.FixedPanel.Panel1;
            splitCode.Name = "splitCode";
            // 
            // splitCode.Panel1
            // 
            splitCode.Panel1.Controls.Add(tvFiles);
            // 
            // splitCode.Panel2
            // 
            splitCode.Panel2.Controls.Add(rtbCode);
            splitCode.Size = new System.Drawing.Size(896, 260);
            splitCode.SplitterDistance = 240;
            splitCode.TabIndex = 0;
            // 
            // tvFiles
            // 
            tvFiles.BorderStyle = System.Windows.Forms.BorderStyle.None;
            tvFiles.Dock = System.Windows.Forms.DockStyle.Fill;
            tvFiles.HideSelection = false;
            tvFiles.Name = "tvFiles";
            tvFiles.TabIndex = 0;
            tvFiles.AfterSelect += tvFiles_AfterSelect;
            tvFiles.NodeMouseDoubleClick += tvFiles_NodeMouseDoubleClick;
            // 
            // rtbCode
            // 
            rtbCode.BackColor = System.Drawing.Color.White;
            rtbCode.BorderStyle = System.Windows.Forms.BorderStyle.None;
            rtbCode.DetectUrls = false;
            rtbCode.Dock = System.Windows.Forms.DockStyle.Fill;
            rtbCode.Font = new System.Drawing.Font("Consolas", 9.5F);
            rtbCode.Name = "rtbCode";
            rtbCode.ReadOnly = true;
            rtbCode.TabIndex = 0;
            rtbCode.Text = "";
            rtbCode.WordWrap = false;
            // 
            // statusStrip
            // 
            statusStrip.BackColor = System.Drawing.Color.White;
            statusStrip.Items.AddRange(new System.Windows.Forms.ToolStripItem[] { lblStatus, progress, btnOpenSolution, btnOpenFolder });
            statusStrip.Location = new System.Drawing.Point(0, 589);
            statusStrip.Name = "statusStrip";
            statusStrip.Size = new System.Drawing.Size(934, 22);
            statusStrip.TabIndex = 3;
            // 
            // lblStatus
            // 
            lblStatus.Name = "lblStatus";
            lblStatus.Spring = true;
            lblStatus.Text = "Ready";
            lblStatus.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // progress
            // 
            progress.Name = "progress";
            progress.Size = new System.Drawing.Size(180, 16);
            progress.Visible = false;
            // 
            // btnOpenSolution
            // 
            btnOpenSolution.IsLink = true;
            btnOpenSolution.LinkBehavior = System.Windows.Forms.LinkBehavior.HoverUnderline;
            btnOpenSolution.Name = "btnOpenSolution";
            btnOpenSolution.Text = "Open in Visual Studio";
            btnOpenSolution.Visible = false;
            btnOpenSolution.Click += btnOpenSolution_Click;
            // 
            // btnOpenFolder
            // 
            btnOpenFolder.IsLink = true;
            btnOpenFolder.LinkBehavior = System.Windows.Forms.LinkBehavior.HoverUnderline;
            btnOpenFolder.Name = "btnOpenFolder";
            btnOpenFolder.Text = "Open folder";
            btnOpenFolder.Visible = false;
            btnOpenFolder.Click += btnOpenFolder_Click;
            // 
            // MainForm
            // 
            AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            BackColor = System.Drawing.Color.White;
            ClientSize = new System.Drawing.Size(934, 611);
            Controls.Add(split);
            Controls.Add(pnlOutput);
            Controls.Add(toolStrip);
            Controls.Add(statusStrip);
            KeyPreview = true;
            MinimumSize = new System.Drawing.Size(700, 480);
            Name = "MainForm";
            StartPosition = System.Windows.Forms.FormStartPosition.CenterScreen;
            Text = "Code-Piler";
            FormClosing += MainForm_FormClosing;
            Shown += MainForm_Shown;
            KeyDown += MainForm_KeyDown;
            toolStrip.ResumeLayout(false);
            toolStrip.PerformLayout();
            pnlOutput.ResumeLayout(false);
            pnlOutput.PerformLayout();
            split.Panel1.ResumeLayout(false);
            split.Panel1.PerformLayout();
            split.Panel2.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)split).EndInit();
            split.ResumeLayout(false);
            menuFiles.ResumeLayout(false);
            tabs.ResumeLayout(false);
            tabLog.ResumeLayout(false);
            tabCode.ResumeLayout(false);
            splitCode.Panel1.ResumeLayout(false);
            splitCode.Panel2.ResumeLayout(false);
            ((System.ComponentModel.ISupportInitialize)splitCode).EndInit();
            splitCode.ResumeLayout(false);
            statusStrip.ResumeLayout(false);
            statusStrip.PerformLayout();
            ResumeLayout(false);
            PerformLayout();
        }

        private System.Windows.Forms.ToolStrip toolStrip;
        private System.Windows.Forms.ToolStripButton btnAdd;
        private System.Windows.Forms.ToolStripButton btnAddFolder;
        private System.Windows.Forms.ToolStripSeparator sep1;
        private System.Windows.Forms.ToolStripButton btnRemove;
        private System.Windows.Forms.ToolStripButton btnClear;
        private System.Windows.Forms.ToolStripButton btnSettings;
        private System.Windows.Forms.TableLayoutPanel pnlOutput;
        private System.Windows.Forms.Label lblOutput;
        private System.Windows.Forms.TextBox txtOutput;
        private System.Windows.Forms.Button btnBrowse;
        private System.Windows.Forms.Button btnConvert;
        private System.Windows.Forms.SplitContainer split;
        private System.Windows.Forms.ListView lvFiles;
        private System.Windows.Forms.ColumnHeader colName;
        private System.Windows.Forms.ColumnHeader colFramework;
        private System.Windows.Forms.ColumnHeader colObfuscator;
        private System.Windows.Forms.ColumnHeader colStatus;
        private System.Windows.Forms.ContextMenuStrip menuFiles;
        private System.Windows.Forms.ToolStripMenuItem miShowInFolder;
        private System.Windows.Forms.ToolStripMenuItem miRemove;
        private System.Windows.Forms.Label lblDrop;
        private System.Windows.Forms.TabControl tabs;
        private System.Windows.Forms.TabPage tabLog;
        private System.Windows.Forms.RichTextBox rtbLog;
        private System.Windows.Forms.TabPage tabCode;
        private System.Windows.Forms.SplitContainer splitCode;
        private System.Windows.Forms.TreeView tvFiles;
        private System.Windows.Forms.RichTextBox rtbCode;
        private System.Windows.Forms.StatusStrip statusStrip;
        private System.Windows.Forms.ToolStripStatusLabel lblStatus;
        private System.Windows.Forms.ToolStripProgressBar progress;
        private System.Windows.Forms.ToolStripStatusLabel btnOpenSolution;
        private System.Windows.Forms.ToolStripStatusLabel btnOpenFolder;
    }
}
