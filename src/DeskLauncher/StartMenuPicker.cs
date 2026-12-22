namespace DeskLauncher;

internal sealed class StartMenuPicker : Form
{
    private static readonly Color Ink = Color.FromArgb(22, 38, 57);
    private static readonly Color Muted = Color.FromArgb(81, 103, 120);
    private static readonly Color Accent = Color.FromArgb(0, 110, 97);
    private static readonly Color Surface = Color.FromArgb(240, 245, 248);
    private static readonly EnumerationOptions FolderEnumeration = new()
    {
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint
    };

    private readonly IReadOnlyList<(string Directory, string Scope)> roots;
    private readonly HashSet<string> alreadyAdded;
    private CancellationTokenSource? loadingCancellation = new();
    private readonly TextBox search = new()
    {
        Name = "StartMenuSearch",
        AccessibleName = "搜索开始菜单里的软件",
        PlaceholderText = "按软件名称或开始菜单文件夹搜索",
        Dock = DockStyle.Fill,
        Margin = new Padding(0, 3, 0, 10)
    };
    private readonly ListView results = new()
    {
        Name = "StartMenuResults",
        AccessibleName = "可添加的开始菜单快捷方式",
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = true,
        HideSelection = false,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
        ShowItemToolTips = true,
        Dock = DockStyle.Fill,
        Margin = Padding.Empty
    };
    private readonly Label empty = new()
    {
        Text = "正在读取开始菜单…",
        TextAlign = ContentAlignment.MiddleCenter,
        ForeColor = Muted,
        BackColor = Color.White,
        Dock = DockStyle.Fill
    };
    private readonly Label status = new()
    {
        AccessibleName = "快捷方式数量",
        AutoSize = true,
        ForeColor = Muted,
        Anchor = AnchorStyles.Left
    };
    private readonly Button add = new()
    {
        Name = "StartMenuAdd",
        Text = "添加所选",
        AutoSize = true,
        MinimumSize = new Size(92, 33),
        FlatStyle = FlatStyle.Flat,
        BackColor = Accent,
        ForeColor = Color.White,
        Enabled = false
    };

    private List<Shortcut> shortcuts = [];
    private int addedCount;
    private bool loading = true;
    private bool refreshing;

    internal string[] SelectedPaths { get; private set; } = [];

    internal StartMenuPicker(IReadOnlyCollection<string> alreadyAddedPaths)
        : this(alreadyAddedPaths,
        [
            (Environment.GetFolderPath(Environment.SpecialFolder.Programs), "当前用户"),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "所有用户")
        ])
    {
    }

    internal StartMenuPicker(
        IReadOnlyCollection<string> alreadyAddedPaths,
        IReadOnlyList<(string Directory, string Scope)> roots)
    {
        this.roots = roots;
        alreadyAdded = new HashSet<string>(alreadyAddedPaths, StringComparer.OrdinalIgnoreCase);

        Text = "从开始菜单添加";
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(675, 460);
        MinimumSize = new Size(550, 385);
        ShowInTaskbar = false;
        MinimizeBox = false;
        BackColor = Surface;
        ForeColor = Ink;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(18, 14, 18, 13),
            ColumnCount = 1,
            RowCount = 4
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var hint = new Label
        {
            Text = "按住 Ctrl 或 Shift 多选。双击可直接添加一项。",
            ForeColor = Muted,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 4)
        };
        var resultArea = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        results.Columns.Add("软件名称");
        results.Columns.Add("开始菜单位置");
        resultArea.Controls.Add(results);
        resultArea.Controls.Add(empty);
        empty.BringToFront();

        var cancel = new Button
        {
            Text = "取消",
            DialogResult = DialogResult.Cancel,
            AutoSize = true,
            MinimumSize = new Size(76, 33)
        };
        add.FlatAppearance.BorderColor = Accent;
        var actions = new FlowLayoutPanel
        {
            AutoSize = true,
            Anchor = AnchorStyles.Right,
            WrapContents = false,
            Margin = Padding.Empty
        };
        actions.Controls.Add(cancel);
        actions.Controls.Add(add);
        var footer = new TableLayoutPanel
        {
            ColumnCount = 2,
            RowCount = 1,
            AutoSize = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 8, 0, 0)
        };
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        footer.Controls.Add(status, 0, 0);
        footer.Controls.Add(actions, 1, 0);

        layout.Controls.Add(hint, 0, 0);
        layout.Controls.Add(search, 0, 1);
        layout.Controls.Add(resultArea, 0, 2);
        layout.Controls.Add(footer, 0, 3);
        Controls.Add(layout);

        CancelButton = cancel;
        AcceptButton = add;
        ActiveControl = search;
        search.TextChanged += (_, _) => RefreshResults();
        results.ClientSizeChanged += (_, _) => ResizeColumns();
        results.SelectedIndexChanged += (_, _) => UpdateStatus();
        results.MouseDoubleClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left &&
                results.GetItemAt(args.X, args.Y)?.Tag is Shortcut shortcut)
            {
                ConfirmSelection([shortcut.Path]);
            }
        };
        add.Click += (_, _) => ConfirmSelection(results.SelectedItems.Cast<ListViewItem>()
            .Select(item => ((Shortcut)item.Tag!).Path).ToArray());
    }

    protected override async void OnShown(EventArgs args)
    {
        base.OnShown(args);
        search.Focus();
        ResizeColumns();
        if (loadingCancellation is null)
            return;

        var token = loadingCancellation.Token;
        try
        {
            var found = await Task.Run(() => ReadShortcuts(roots, token), token);
            if (token.IsCancellationRequested)
                return;

            addedCount = found.RemoveAll(shortcut => alreadyAdded.Contains(shortcut.Path));
            shortcuts = found;
            loading = false;
            RefreshResults();
        }
        catch (OperationCanceledException)
        {
            // The dialog closed before enumeration finished.
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs args)
    {
        loadingCancellation?.Cancel();
        base.OnFormClosed(args);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && loadingCancellation is { } cancellation)
        {
            loadingCancellation = null;
            cancellation.Cancel();
            cancellation.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override bool ProcessCmdKey(ref Message message, Keys keyData)
    {
        if (!search.Focused || keyData is not (Keys.Down or Keys.Enter) || results.Items.Count == 0)
            return base.ProcessCmdKey(ref message, keyData);

        if (results.SelectedItems.Count == 0)
            results.Items[0].Selected = true;
        results.SelectedItems[0].Focused = true;
        results.Focus();
        return true;
    }

    private void RefreshResults()
    {
        if (loading)
            return;

        string[] terms = search.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var selection = new HashSet<string>(
            results.SelectedItems.Cast<ListViewItem>().Select(row => ((Shortcut)row.Tag!).Path),
            StringComparer.OrdinalIgnoreCase);
        var matching = shortcuts.Where(shortcut => terms.All(term =>
            shortcut.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
            shortcut.Location.Contains(term, StringComparison.OrdinalIgnoreCase)));

        refreshing = true;
        results.BeginUpdate();
        try
        {
            results.Items.Clear();
            foreach (var shortcut in matching)
            {
                var row = new ListViewItem(shortcut.Name) { Tag = shortcut, ToolTipText = shortcut.Path };
                row.SubItems.Add(shortcut.Location);
                results.Items.Add(row);
                row.Selected = selection.Contains(shortcut.Path);
            }
        }
        finally
        {
            results.EndUpdate();
            refreshing = false;
        }

        empty.Text = shortcuts.Count == 0
            ? addedCount == 0 ? "开始菜单中没有找到可添加的快捷方式。" : "找到的快捷方式都已在当前清单中。"
            : "没有符合搜索条件的快捷方式。";
        empty.Visible = results.Items.Count == 0;
        UpdateStatus();
        ResizeColumns();
    }

    private void UpdateStatus()
    {
        if (refreshing || loading)
            return;

        int selected = results.SelectedItems.Count;
        status.Text = $"{results.Items.Count} 项可添加 · 已选 {selected} 项";
        if (addedCount > 0)
            status.Text += $" · 当前清单已有 {addedCount} 项";
        add.Enabled = selected > 0;
    }

    private void ResizeColumns()
    {
        int width = Math.Max(240, results.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 4);
        results.Columns[0].Width = width * 45 / 100;
        results.Columns[1].Width = width - results.Columns[0].Width;
    }

    private void ConfirmSelection(string[] paths)
    {
        if (paths.Length == 0)
            return;

        SelectedPaths = paths;
        DialogResult = DialogResult.OK;
        Close();
    }

    private static List<Shortcut> ReadShortcuts(
        IReadOnlyList<(string Directory, string Scope)> roots, CancellationToken token)
    {
        var found = new List<Shortcut>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (directory, scope) in roots)
        {
            if (string.IsNullOrWhiteSpace(directory))
                continue;

            var root = new DirectoryInfo(directory);
            var pending = new Stack<DirectoryInfo>();
            pending.Push(root);
            while (pending.TryPop(out var folder))
            {
                token.ThrowIfCancellationRequested();
                FileSystemInfo[] children;
                try
                {
                    children = folder.GetFileSystemInfos("*", FolderEnumeration);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    continue;
                }

                foreach (var child in children)
                {
                    if (child is DirectoryInfo subfolder)
                    {
                        pending.Push(subfolder);
                    }
                    else if (child.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase) &&
                        seen.Add(child.FullName))
                    {
                        string location = Path.GetRelativePath(root.FullName, folder.FullName);
                        found.Add(new Shortcut(
                            child.FullName,
                            Path.GetFileNameWithoutExtension(child.Name),
                            location == "." ? scope : $"{scope} · {location}"));
                    }
                }
            }
        }

        return found.OrderBy(shortcut => shortcut.Name, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(shortcut => shortcut.Location, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private sealed record Shortcut(string Path, string Name, string Location);
}
