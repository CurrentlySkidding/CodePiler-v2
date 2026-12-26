namespace CodePiler
{
    partial class SettingsForm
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
            tabs = new System.Windows.Forms.TabControl();
            tabGeneral = new System.Windows.Forms.TabPage();
            flowGeneral = new System.Windows.Forms.FlowLayoutPanel();
            chkAutoConvert = new System.Windows.Forms.CheckBox();
            chkOpenWhenDone = new System.Windows.Forms.CheckBox();
            chkOneSolution = new System.Windows.Forms.CheckBox();
            chkFolders = new System.Windows.Forms.CheckBox();
            chkOverwrite = new System.Windows.Forms.CheckBox();
            chkNuGet = new System.Windows.Forms.CheckBox();
            chkCopyRefs = new System.Windows.Forms.CheckBox();
            chkXaml = new System.Windows.Forms.CheckBox();
            chkVerify = new System.Windows.Forms.CheckBox();
            tabDeob = new System.Windows.Forms.TabPage();
            flowDeob = new System.Windows.Forms.FlowLayoutPanel();
            lblMode = new System.Windows.Forms.Label();
            cboMode = new System.Windows.Forms.ComboBox();
            chkUnpack = new System.Windows.Forms.CheckBox();
            chkFlow = new System.Windows.Forms.CheckBox();
            chkStrings = new System.Windows.Forms.CheckBox();
            chkProxies = new System.Windows.Forms.CheckBox();
            chkJunk = new System.Windows.Forms.CheckBox();
            chkRename = new System.Windows.Forms.CheckBox();
            tabCode = new System.Windows.Forms.TabPage();
            flowCode = new System.Windows.Forms.FlowLayoutPanel();
            lblIndent = new System.Windows.Forms.Label();
            cboIndent = new System.Windows.Forms.ComboBox();
            chkLocals = new System.Windows.Forms.CheckBox();
            chkClean = new System.Windows.Forms.CheckBox();
            chkFlatten = new System.Windows.Forms.CheckBox();
            chkDesigner = new System.Windows.Forms.CheckBox();
            chkFileScoped = new System.Windows.Forms.CheckBox();
            btnDefaults = new System.Windows.Forms.Button();
            btnOk = new System.Windows.Forms.Button();
            btnCancel = new System.Windows.Forms.Button();
            tabs.SuspendLayout();
            SuspendLayout();
            // 
            // tabs
            // 
            tabs.Anchor = System.Windows.Forms.AnchorStyles.Top | System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left | System.Windows.Forms.AnchorStyles.Right;
            tabs.Controls.Add(tabGeneral);
            tabs.Controls.Add(tabDeob);
            tabs.Controls.Add(tabCode);
            tabs.Location = new System.Drawing.Point(12, 12);
            tabs.Name = "tabs";
            tabs.SelectedIndex = 0;
            tabs.Size = new System.Drawing.Size(510, 352);
            tabs.TabIndex = 0;
            // 
            // tabGeneral
            // 
            tabGeneral.Controls.Add(flowGeneral);
            tabGeneral.Name = "tabGeneral";
            tabGeneral.Text = "General";
            tabGeneral.UseVisualStyleBackColor = true;
            // 
            // flowGeneral
            // 
            flowGeneral.Controls.Add(chkAutoConvert);
            flowGeneral.Controls.Add(chkOpenWhenDone);
            flowGeneral.Controls.Add(chkOneSolution);
            flowGeneral.Controls.Add(chkFolders);
            flowGeneral.Controls.Add(chkOverwrite);
            flowGeneral.Controls.Add(chkNuGet);
            flowGeneral.Controls.Add(chkCopyRefs);
            flowGeneral.Controls.Add(chkXaml);
            flowGeneral.Controls.Add(chkVerify);
            flowGeneral.Dock = System.Windows.Forms.DockStyle.Fill;
            flowGeneral.FlowDirection = System.Windows.Forms.FlowDirection.TopDown;
            flowGeneral.Name = "flowGeneral";
            flowGeneral.Padding = new System.Windows.Forms.Padding(10);
            flowGeneral.TabIndex = 0;
            flowGeneral.WrapContents = false;
            // 
            // chkAutoConvert
            // 
            chkAutoConvert.AutoSize = true;
            chkAutoConvert.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkAutoConvert.Name = "chkAutoConvert";
            chkAutoConvert.TabIndex = 0;
            chkAutoConvert.Text = "Start converting as soon as files are added";
            chkAutoConvert.UseVisualStyleBackColor = true;
            // 
            // chkOpenWhenDone
            // 
            chkOpenWhenDone.AutoSize = true;
            chkOpenWhenDone.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkOpenWhenDone.Name = "chkOpenWhenDone";
            chkOpenWhenDone.TabIndex = 1;
            chkOpenWhenDone.Text = "Open the output folder when it's done";
            chkOpenWhenDone.UseVisualStyleBackColor = true;
            // 
            // chkOneSolution
            // 
            chkOneSolution.AutoSize = true;
            chkOneSolution.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkOneSolution.Name = "chkOneSolution";
            chkOneSolution.TabIndex = 2;
            chkOneSolution.Text = "Put all files into one solution";
            chkOneSolution.UseVisualStyleBackColor = true;
            // 
            // chkFolders
            // 
            chkFolders.AutoSize = true;
            chkFolders.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkFolders.Name = "chkFolders";
            chkFolders.TabIndex = 3;
            chkFolders.Text = "Make folders for namespaces";
            chkFolders.UseVisualStyleBackColor = true;
            // 
            // chkOverwrite
            // 
            chkOverwrite.AutoSize = true;
            chkOverwrite.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkOverwrite.Name = "chkOverwrite";
            chkOverwrite.TabIndex = 4;
            chkOverwrite.Text = "Replace the old output when converting the same file again (loses any edits in it)";
            chkOverwrite.UseVisualStyleBackColor = true;
            // 
            // chkNuGet
            // 
            chkNuGet.AutoSize = true;
            chkNuGet.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkNuGet.Name = "chkNuGet";
            chkNuGet.TabIndex = 5;
            chkNuGet.Text = "Use NuGet packages for known references";
            chkNuGet.UseVisualStyleBackColor = true;
            // 
            // chkCopyRefs
            // 
            chkCopyRefs.AutoSize = true;
            chkCopyRefs.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkCopyRefs.Name = "chkCopyRefs";
            chkCopyRefs.TabIndex = 6;
            chkCopyRefs.Text = "Copy other referenced DLLs into the project";
            chkCopyRefs.UseVisualStyleBackColor = true;
            // 
            // chkXaml
            // 
            chkXaml.AutoSize = true;
            chkXaml.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkXaml.Name = "chkXaml";
            chkXaml.TabIndex = 7;
            chkXaml.Text = "Turn WPF BAML back into XAML";
            chkXaml.UseVisualStyleBackColor = true;
            // 
            // chkVerify
            // 
            chkVerify.AutoSize = true;
            chkVerify.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkVerify.Name = "chkVerify";
            chkVerify.TabIndex = 8;
            chkVerify.Text = "Try to build the result and list the errors (needs the .NET SDK)";
            chkVerify.UseVisualStyleBackColor = true;
            // 
            // tabDeob
            // 
            tabDeob.Controls.Add(flowDeob);
            tabDeob.Name = "tabDeob";
            tabDeob.Text = "Deobfuscation";
            tabDeob.UseVisualStyleBackColor = true;
            // 
            // flowDeob
            // 
            flowDeob.Controls.Add(lblMode);
            flowDeob.Controls.Add(cboMode);
            flowDeob.Controls.Add(chkUnpack);
            flowDeob.Controls.Add(chkFlow);
            flowDeob.Controls.Add(chkStrings);
            flowDeob.Controls.Add(chkProxies);
            flowDeob.Controls.Add(chkJunk);
            flowDeob.Controls.Add(chkRename);
            flowDeob.Dock = System.Windows.Forms.DockStyle.Fill;
            flowDeob.FlowDirection = System.Windows.Forms.FlowDirection.TopDown;
            flowDeob.Name = "flowDeob";
            flowDeob.Padding = new System.Windows.Forms.Padding(10);
            flowDeob.TabIndex = 0;
            flowDeob.WrapContents = false;
            // 
            // lblMode
            // 
            lblMode.AutoSize = true;
            lblMode.Margin = new System.Windows.Forms.Padding(3, 3, 3, 3);
            lblMode.Name = "lblMode";
            lblMode.TabIndex = 0;
            lblMode.Text = "Deobfuscate:";
            // 
            // cboMode
            // 
            cboMode.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            cboMode.Items.AddRange(new object[] { "Automatically, when a file looks obfuscated", "Always", "Never" });
            cboMode.Margin = new System.Windows.Forms.Padding(3, 0, 3, 10);
            cboMode.Name = "cboMode";
            cboMode.Size = new System.Drawing.Size(300, 23);
            cboMode.TabIndex = 1;
            cboMode.SelectedIndexChanged += UpdateEnabled;
            // 
            // chkUnpack
            // 
            chkUnpack.AutoSize = true;
            chkUnpack.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkUnpack.Name = "chkUnpack";
            chkUnpack.TabIndex = 2;
            chkUnpack.Text = "Unpack packed, tampered and embedded files";
            chkUnpack.UseVisualStyleBackColor = true;
            // 
            // chkFlow
            // 
            chkFlow.AutoSize = true;
            chkFlow.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkFlow.Name = "chkFlow";
            chkFlow.TabIndex = 3;
            chkFlow.Text = "Untangle control flow";
            chkFlow.UseVisualStyleBackColor = true;
            // 
            // chkStrings
            // 
            chkStrings.AutoSize = true;
            chkStrings.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkStrings.Name = "chkStrings";
            chkStrings.TabIndex = 4;
            chkStrings.Text = "Decrypt strings and constants";
            chkStrings.UseVisualStyleBackColor = true;
            // 
            // chkProxies
            // 
            chkProxies.AutoSize = true;
            chkProxies.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkProxies.Name = "chkProxies";
            chkProxies.TabIndex = 5;
            chkProxies.Text = "Remove proxy calls";
            chkProxies.UseVisualStyleBackColor = true;
            // 
            // chkJunk
            // 
            chkJunk.AutoSize = true;
            chkJunk.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkJunk.Name = "chkJunk";
            chkJunk.TabIndex = 6;
            chkJunk.Text = "Remove anti-debug code and other junk";
            chkJunk.UseVisualStyleBackColor = true;
            // 
            // chkRename
            // 
            chkRename.AutoSize = true;
            chkRename.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkRename.Name = "chkRename";
            chkRename.TabIndex = 7;
            chkRename.Text = "Give scrambled names readable ones";
            chkRename.UseVisualStyleBackColor = true;
            // 
            // tabCode
            // 
            tabCode.Controls.Add(flowCode);
            tabCode.Name = "tabCode";
            tabCode.Text = "Code Style";
            tabCode.UseVisualStyleBackColor = true;
            // 
            // flowCode
            // 
            flowCode.Controls.Add(lblIndent);
            flowCode.Controls.Add(cboIndent);
            flowCode.Controls.Add(chkLocals);
            flowCode.Controls.Add(chkClean);
            flowCode.Controls.Add(chkFlatten);
            flowCode.Controls.Add(chkDesigner);
            flowCode.Controls.Add(chkFileScoped);
            flowCode.Dock = System.Windows.Forms.DockStyle.Fill;
            flowCode.FlowDirection = System.Windows.Forms.FlowDirection.TopDown;
            flowCode.Name = "flowCode";
            flowCode.Padding = new System.Windows.Forms.Padding(10);
            flowCode.TabIndex = 0;
            flowCode.WrapContents = false;
            // 
            // lblIndent
            // 
            lblIndent.AutoSize = true;
            lblIndent.Margin = new System.Windows.Forms.Padding(3, 3, 3, 3);
            lblIndent.Name = "lblIndent";
            lblIndent.TabIndex = 0;
            lblIndent.Text = "Indent with:";
            // 
            // cboIndent
            // 
            cboIndent.DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList;
            cboIndent.Items.AddRange(new object[] { "Spaces", "Tabs" });
            cboIndent.Margin = new System.Windows.Forms.Padding(3, 0, 3, 10);
            cboIndent.Name = "cboIndent";
            cboIndent.Size = new System.Drawing.Size(300, 23);
            cboIndent.TabIndex = 1;
            // 
            // chkLocals
            // 
            chkLocals.AutoSize = true;
            chkLocals.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkLocals.Name = "chkLocals";
            chkLocals.TabIndex = 2;
            chkLocals.Text = "Better local variable names";
            chkLocals.UseVisualStyleBackColor = true;
            // 
            // chkClean
            // 
            chkClean.AutoSize = true;
            chkClean.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkClean.Name = "chkClean";
            chkClean.TabIndex = 3;
            chkClean.Text = "Clean up decompiler leftovers and spacing";
            chkClean.UseVisualStyleBackColor = true;
            chkClean.CheckedChanged += UpdateEnabled;
            // 
            // chkFlatten
            // 
            chkFlatten.AutoSize = true;
            chkFlatten.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkFlatten.Name = "chkFlatten";
            chkFlatten.TabIndex = 4;
            chkFlatten.Text = "Return early instead of nesting whole methods in an if";
            chkFlatten.UseVisualStyleBackColor = true;
            // 
            // chkDesigner
            // 
            chkDesigner.AutoSize = true;
            chkDesigner.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkDesigner.Name = "chkDesigner";
            chkDesigner.TabIndex = 5;
            chkDesigner.Text = "Split forms into .cs and .Designer.cs";
            chkDesigner.UseVisualStyleBackColor = true;
            // 
            // chkFileScoped
            // 
            chkFileScoped.AutoSize = true;
            chkFileScoped.Margin = new System.Windows.Forms.Padding(3, 3, 3, 5);
            chkFileScoped.Name = "chkFileScoped";
            chkFileScoped.TabIndex = 6;
            chkFileScoped.Text = "File-scoped namespaces";
            chkFileScoped.UseVisualStyleBackColor = true;
            // 
            // btnDefaults
            // 
            btnDefaults.Anchor = System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Left;
            btnDefaults.Location = new System.Drawing.Point(12, 374);
            btnDefaults.Name = "btnDefaults";
            btnDefaults.Size = new System.Drawing.Size(85, 27);
            btnDefaults.TabIndex = 1;
            btnDefaults.Text = "&Defaults";
            btnDefaults.UseVisualStyleBackColor = true;
            btnDefaults.Click += btnDefaults_Click;
            // 
            // btnOk
            // 
            btnOk.Anchor = System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right;
            btnOk.DialogResult = System.Windows.Forms.DialogResult.OK;
            btnOk.Location = new System.Drawing.Point(346, 374);
            btnOk.Name = "btnOk";
            btnOk.Size = new System.Drawing.Size(85, 27);
            btnOk.TabIndex = 2;
            btnOk.Text = "OK";
            btnOk.UseVisualStyleBackColor = true;
            btnOk.Click += btnOk_Click;
            // 
            // btnCancel
            // 
            btnCancel.Anchor = System.Windows.Forms.AnchorStyles.Bottom | System.Windows.Forms.AnchorStyles.Right;
            btnCancel.DialogResult = System.Windows.Forms.DialogResult.Cancel;
            btnCancel.Location = new System.Drawing.Point(437, 374);
            btnCancel.Name = "btnCancel";
            btnCancel.Size = new System.Drawing.Size(85, 27);
            btnCancel.TabIndex = 3;
            btnCancel.Text = "Cancel";
            btnCancel.UseVisualStyleBackColor = true;
            // 
            // SettingsForm
            // 
            AcceptButton = btnOk;
            AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            BackColor = System.Drawing.Color.White;
            CancelButton = btnCancel;
            ClientSize = new System.Drawing.Size(534, 411);
            Controls.Add(tabs);
            Controls.Add(btnDefaults);
            Controls.Add(btnOk);
            Controls.Add(btnCancel);
            FormBorderStyle = System.Windows.Forms.FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            Name = "SettingsForm";
            ShowInTaskbar = false;
            StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            Text = "Settings";
            tabs.ResumeLayout(false);
            ResumeLayout(false);
        }

        private System.Windows.Forms.TabControl tabs;
        private System.Windows.Forms.TabPage tabGeneral;
        private System.Windows.Forms.FlowLayoutPanel flowGeneral;
        private System.Windows.Forms.CheckBox chkAutoConvert;
        private System.Windows.Forms.CheckBox chkOpenWhenDone;
        private System.Windows.Forms.CheckBox chkOneSolution;
        private System.Windows.Forms.CheckBox chkFolders;
        private System.Windows.Forms.CheckBox chkOverwrite;
        private System.Windows.Forms.CheckBox chkNuGet;
        private System.Windows.Forms.CheckBox chkCopyRefs;
        private System.Windows.Forms.CheckBox chkXaml;
        private System.Windows.Forms.CheckBox chkVerify;
        private System.Windows.Forms.TabPage tabDeob;
        private System.Windows.Forms.FlowLayoutPanel flowDeob;
        private System.Windows.Forms.Label lblMode;
        private System.Windows.Forms.ComboBox cboMode;
        private System.Windows.Forms.CheckBox chkUnpack;
        private System.Windows.Forms.CheckBox chkFlow;
        private System.Windows.Forms.CheckBox chkStrings;
        private System.Windows.Forms.CheckBox chkProxies;
        private System.Windows.Forms.CheckBox chkJunk;
        private System.Windows.Forms.CheckBox chkRename;
        private System.Windows.Forms.TabPage tabCode;
        private System.Windows.Forms.FlowLayoutPanel flowCode;
        private System.Windows.Forms.Label lblIndent;
        private System.Windows.Forms.ComboBox cboIndent;
        private System.Windows.Forms.CheckBox chkLocals;
        private System.Windows.Forms.CheckBox chkClean;
        private System.Windows.Forms.CheckBox chkFlatten;
        private System.Windows.Forms.CheckBox chkDesigner;
        private System.Windows.Forms.CheckBox chkFileScoped;
        private System.Windows.Forms.Button btnDefaults;
        private System.Windows.Forms.Button btnOk;
        private System.Windows.Forms.Button btnCancel;
    }
}
