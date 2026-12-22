using System.Runtime.InteropServices;

namespace DeskLauncher;

internal sealed class LauncherForm : Form
{
    private const string RowDragFormat = "DeskLauncher.LauncherItem";
    private static readonly Color Ink = Color.FromArgb(22, 38, 57);
    private static readonly Color Muted = Color.FromArgb(81, 103, 120);
    private static readonly Color Background = Color.FromArgb(240, 245, 248);
    private static readonly Color Border = Color.FromArgb(205, 220, 228);
    private static readonly Color Accent = Color.FromArgb(0, 110, 97);
    private static readonly Color Header = Color.FromArgb(15, 33, 50);

    private readonly LauncherStore store;
    private readonly ListView list = new();
    private readonly ComboBox profiles = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        DisplayMember = nameof(LauncherProfile.Name),
        AccessibleName = "当前清单",
        Width = 180,
        DropDownWidth = 250,
        Margin = new Padding(12, 4, 9, 0)
    };
    private readonly ImageList itemIcons = new() { ColorDepth = ColorDepth.Depth32Bit, ImageSize = new Size(24, 24) };
    private readonly Label status = new();
    private readonly Label summary = new();
    private readonly Label emptyList = new();
    private readonly Button launchGroup = MakeButton("启动", 120, Accent, Color.White, Accent);
    private readonly Button browseStartMenu = MakeButton("从开始菜单添加", 136);
    private readonly Button browseFiles = MakeButton("选择文件", 105);
    private readonly Button addProfile = MakeButton("新建", 65);
    private readonly Button copyProfile = MakeButton("复制清单", 90);
    private readonly Button renameProfile = MakeButton("重命名", 72);
    private readonly Button removeProfile = MakeButton("删除清单", 90);
    private readonly Button launchSelected = MakeButton("启动所选", 96);
    private readonly Button setDelay = MakeButton("设置延迟", 90);
    private readonly Button replacePath = MakeButton("重新定位", 90);
    private readonly Button showError = MakeButton("查看原因", 90);
    private readonly Button moveUp = MakeButton("上移", 62);
    private readonly Button moveDown = MakeButton("下移", 62);
    private readonly Button remove = MakeButton("移除", 62);
    private readonly NotifyIcon tray = new();
    private readonly ContextMenuStrip trayMenu = new();
    private readonly Dictionary<Guid, ItemResult> results = new();
    private CancellationTokenSource? launchCancellation;
    private LauncherItem? draggedItem;
    private ListViewItem? dropHighlight;
    private long nextDragScroll;
    private bool syncingProfiles;
    private bool syncingList;
    private bool exiting;
    private bool IsLaunching => launchCancellation is not null;

    internal LauncherForm(LauncherStore store)
    {
        this.store = store;
        Text = Program.AppName;
        AccessibleName = Program.AppName;
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        MinimumSize = new Size(830, 600);
        ClientSize = new Size(970, 655);
        BackColor = Background;
        ForeColor = Ink;

        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(BuildHeader(), 0, 0);
        root.Controls.Add(BuildBody(), 0, 1);
        Controls.Add(root);

        trayMenu.Items.Add("打开管理面板", null, (_, _) => ShowManager());
        trayMenu.Items.Add(new ToolStripSeparator());
        trayMenu.Items.Add("退出桌面启动器", null, (_, _) =>
        {
            exiting = true;
            Close();
        });
        tray.Icon = Icon ?? SystemIcons.Application;
        tray.Text = Program.AppName;
        tray.ContextMenuStrip = trayMenu;
        tray.Visible = true;
        tray.DoubleClick += (_, _) => ShowManager();

        RefreshProfiles();
        SetStatus(store.Items.Count == 0 ? "将桌面上的软件拖入上方区域，即可开始使用。" : "已读取保存的启动清单。");
    }

    private Control BuildHeader()
    {
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = new Padding(25, 0, 25, 0),
            BackColor = Header,
            ColumnCount = 3,
            RowCount = 1
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 58));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var logo = new PictureBox
        {
            Size = new Size(44, 44),
            Anchor = AnchorStyles.Left,
            Margin = Padding.Empty,
            SizeMode = PictureBoxSizeMode.Zoom,
            Image = Icon?.ToBitmap()
        };
        Disposed += (_, _) => logo.Image?.Dispose();
        header.Controls.Add(logo, 0, 0);

        var titles = Row(FlowDirection.TopDown, AnchorStyles.Left);
        var title = TextLabel(Program.AppName, 19, Color.White, FontStyle.Bold);
        title.Margin = new Padding(0, 0, 0, 4);
        titles.Controls.Add(title);
        titles.Controls.Add(TextLabel("关闭窗口后，可从系统托盘重新打开", 9.5f, Color.FromArgb(183, 210, 218)));
        header.Controls.Add(titles, 1, 0);

        var actions = Row(FlowDirection.LeftToRight, AnchorStyles.Right);
        var createShortcut = MakeButton("创建桌面入口", 132, Color.FromArgb(27, 49, 68), Color.White,
            Color.FromArgb(73, 102, 119));
        createShortcut.Click += (_, _) => CreateDesktopShortcut();
        launchGroup.Click += async (_, _) => await StartOrCancelBatch();
        launchGroup.AccessibleDescription = "启动清单中所有勾选的软件";
        launchGroup.EnabledChanged += (_, _) =>
        {
            launchGroup.BackColor = launchGroup.Enabled ? Accent : Color.FromArgb(190, 210, 213);
            launchGroup.FlatAppearance.BorderColor = launchGroup.BackColor;
        };
        actions.Controls.Add(createShortcut);
        actions.Controls.Add(launchGroup);
        header.Controls.Add(actions, 2, 0);
        return header;
    }

    private Control BuildBody()
    {
        var body = new TableLayoutPanel
        {
            ColumnCount = 1,
            RowCount = 4,
            Dock = DockStyle.Fill,
            Padding = new Padding(25, 20, 25, 8),
            Margin = Padding.Empty
        };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 104));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 17));
        body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        body.RowStyles.Add(new RowStyle(SizeType.Absolute, 31));
        body.Controls.Add(BuildDropArea(), 0, 0);
        body.Controls.Add(BuildLibrary(), 0, 2);

        status.AutoEllipsis = true;
        status.Dock = DockStyle.Fill;
        status.TextAlign = ContentAlignment.MiddleLeft;
        status.ForeColor = Muted;
        status.AccessibleRole = AccessibleRole.StatusBar;
        body.Controls.Add(status, 0, 3);
        ConnectDrop(body);
        return body;
    }

    private Control BuildDropArea()
    {
        var drop = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = new Padding(20, 0, 16, 0),
            BackColor = Color.FromArgb(228, 243, 241),
            ColumnCount = 3,
            RowCount = 1
        };
        drop.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 54));
        drop.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        drop.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        drop.Paint += (_, e) =>
        {
            using var brush = new Pen(Color.FromArgb(111, 163, 156)) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
            e.Graphics.DrawRectangle(brush, 0, 0, drop.Width - 1, drop.Height - 1);
        };

        var plus = new Label
        {
            Text = "+",
            Font = new Font("Segoe UI", 22, FontStyle.Regular),
            Size = new Size(38, 38),
            Anchor = AnchorStyles.Left,
            BackColor = Color.FromArgb(199, 230, 225),
            ForeColor = Accent,
            TextAlign = ContentAlignment.MiddleCenter,
            Margin = Padding.Empty
        };
        drop.Controls.Add(plus, 0, 0);

        var instructions = Row(FlowDirection.TopDown, AnchorStyles.Left);
        var instruction = TextLabel("把桌面上的软件拖到这里", 13, Ink, FontStyle.Bold);
        instruction.Margin = new Padding(0, 0, 0, 6);
        var formats = TextLabel("支持软件快捷方式（.lnk / .url）和程序（.exe）", 9.5f, Muted);
        instructions.Controls.Add(instruction);
        instructions.Controls.Add(formats);
        drop.Controls.Add(instructions, 1, 0);

        var actions = Row(FlowDirection.LeftToRight, AnchorStyles.Right);
        browseStartMenu.Click += (_, _) => BrowseStartMenu();
        browseFiles.Click += (_, _) => Browse();
        actions.Controls.Add(browseStartMenu);
        actions.Controls.Add(browseFiles);
        drop.Controls.Add(actions, 2, 0);

        foreach (var target in new Control[] { drop, plus, instructions, instruction, formats })
        {
            ConnectDrop(target);
            target.DragEnter += (_, e) =>
            {
                if (e.Effect == DragDropEffects.Copy)
                    drop.BackColor = Color.FromArgb(208, 235, 231);
            };
            target.DragLeave += (_, _) => drop.BackColor = Color.FromArgb(228, 243, 241);
            target.DragDrop += (_, _) => drop.BackColor = Color.FromArgb(228, 243, 241);
        }

        return drop;
    }

    private Control BuildLibrary()
    {
        var library = new TableLayoutPanel
        {
            ColumnCount = 1,
            RowCount = 4,
            Dock = DockStyle.Fill,
            Margin = Padding.Empty,
            Padding = new Padding(15, 4, 15, 3),
            BackColor = Color.White
        };
        library.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        library.RowStyles.Add(new RowStyle(SizeType.Absolute, 51));
        library.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        library.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        library.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));

        var profileBar = Row(FlowDirection.LeftToRight, AnchorStyles.Left);
        var caption = TextLabel("启动清单", 13, Ink, FontStyle.Bold);
        caption.Margin = new Padding(0, 6, 0, 0);
        profiles.SelectedIndexChanged += (_, _) => ChangeProfile();
        addProfile.Click += (_, _) => EditProfile(create: true);
        copyProfile.Click += (_, _) => DuplicateProfile();
        renameProfile.Click += (_, _) => EditProfile(create: false);
        removeProfile.Click += (_, _) => DeleteProfile();
        profileBar.Controls.Add(caption);
        profileBar.Controls.Add(profiles);
        profileBar.Controls.Add(addProfile);
        profileBar.Controls.Add(copyProfile);
        profileBar.Controls.Add(renameProfile);
        profileBar.Controls.Add(removeProfile);
        library.Controls.Add(profileBar, 0, 0);
        summary.Dock = DockStyle.Fill;
        summary.Margin = Padding.Empty;
        summary.TextAlign = ContentAlignment.MiddleLeft;
        summary.ForeColor = Muted;
        library.Controls.Add(summary, 0, 1);

        list.AccessibleName = "软件列表。勾选加入批量启动。可拖动行调整顺序。";
        list.Dock = DockStyle.Fill;
        list.Margin = Padding.Empty;
        list.View = View.Details;
        list.FullRowSelect = true;
        list.CheckBoxes = true;
        list.MultiSelect = false;
        list.HideSelection = false;
        list.HeaderStyle = ColumnHeaderStyle.Nonclickable;
        list.BorderStyle = BorderStyle.FixedSingle;
        list.ShowItemToolTips = true;
        list.SmallImageList = itemIcons;
        list.Columns.Add("软件", 225);
        list.Columns.Add("延迟", 74);
        list.Columns.Add("启动结果", 142);
        list.Columns.Add("原始位置", 390);
        list.Resize += (_, _) => ResizeColumns();
        list.ItemCheck += ChangeItemCheck;
        list.SelectedIndexChanged += (_, _) => UpdateActions();
        list.ItemActivate += async (_, _) => await StartSelected();
        list.ItemDrag += DragItem;
        list.AllowDrop = true;
        list.DragEnter += UpdateListDrag;
        list.DragOver += UpdateListDrag;
        list.DragDrop += DropOnList;
        list.DragLeave += (_, _) => HighlightDropRow(null);

        emptyList.Dock = DockStyle.Fill;
        emptyList.Text = "还没有添加软件";
        emptyList.TextAlign = ContentAlignment.MiddleCenter;
        emptyList.ForeColor = Muted;
        emptyList.BackColor = Color.FromArgb(248, 251, 253);
        emptyList.BorderStyle = BorderStyle.FixedSingle;
        ConnectDrop(emptyList);

        var listArea = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        listArea.Controls.Add(list);
        listArea.Controls.Add(emptyList);
        emptyList.BringToFront();
        library.Controls.Add(listArea, 0, 2);

        var commands = Row(FlowDirection.LeftToRight, AnchorStyles.Left);
        launchSelected.Click += async (_, _) => await StartSelected();
        setDelay.Click += (_, _) => ChangeDelay();
        replacePath.Click += (_, _) => ReplaceSelectedPath();
        showError.Click += (_, _) => ShowSelectedError();
        moveUp.Click += (_, _) => MoveSelected(-1);
        moveDown.Click += (_, _) => MoveSelected(1);
        remove.Click += (_, _) => RemoveSelected();
        foreach (var button in new[] { launchSelected, setDelay, replacePath, showError, moveUp, moveDown, remove })
            commands.Controls.Add(button);
        library.Controls.Add(commands, 0, 3);
        return library;
    }

    private void ConnectDrop(Control control)
    {
        control.AllowDrop = true;
        control.DragEnter += (_, e) =>
        {
            e.Effect = !IsLaunching && e.Data?.GetDataPresent(DataFormats.FileDrop) == true
                ? e.AllowedEffect & DragDropEffects.Copy : DragDropEffects.None;
        };
        control.DragDrop += (_, e) =>
        {
            if (!IsLaunching && e.Data?.GetData(DataFormats.FileDrop) is string[] paths)
                AddPaths(paths);
        };
    }

    private void Browse()
    {
        if (IsLaunching)
            return;
        using var picker = CreateFilePicker("选择软件或快捷方式", multiselect: true);
        if (picker.ShowDialog(this) == DialogResult.OK)
            AddPaths(picker.FileNames);
    }

    private void BrowseStartMenu()
    {
        if (IsLaunching)
            return;
        using var picker = new StartMenuPicker(store.Items.Select(item => item.SourcePath).ToArray())
        {
            Icon = Icon
        };
        if (picker.ShowDialog(this) == DialogResult.OK)
            AddPaths(picker.SelectedPaths);
    }

    private static OpenFileDialog CreateFilePicker(string title, bool multiselect) => new()
    {
        Title = title,
        InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        Filter = "软件和快捷方式|*.exe;*.lnk;*.url|所有文件|*.*",
        Multiselect = multiselect,
        DereferenceLinks = false
    };

    private void RefreshProfiles()
    {
        syncingProfiles = true;
        try
        {
            profiles.Items.Clear();
            profiles.Items.AddRange(store.Profiles.Cast<object>().ToArray());
            profiles.SelectedItem = store.ActiveProfile;
        }
        finally
        {
            syncingProfiles = false;
        }
        RefreshList();
    }

    private void ChangeProfile()
    {
        if (syncingProfiles || IsLaunching || profiles.SelectedItem is not LauncherProfile profile)
            return;

        try
        {
            store.SelectProfile(profile);
            RefreshList();
            SetStatus($"已切换到「{profile.Name}」。");
        }
        catch (Exception exception)
        {
            RefreshProfiles();
            ReportError(exception);
        }
    }

    private void EditProfile(bool create)
    {
        var profile = store.ActiveProfile;
        string? name = AskForProfileName(create ? "新建清单" : "重命名清单", create ? "" : profile.Name);
        if (name is null)
            return;

        Perform(() =>
        {
            if (create)
                profile = store.CreateProfile(name);
            else
                store.RenameProfile(profile, name);
            RefreshProfiles();
            SetStatus(create ? $"已新建「{profile.Name}」。" : $"清单已改名为「{profile.Name}」。");
        });
    }

    private void DuplicateProfile()
    {
        var source = store.ActiveProfile;
        string baseName = $"{source.Name} 副本";
        string suggestedName = baseName;
        for (int suffix = 2; store.Profiles.Any(profile =>
                 string.Equals(profile.Name, suggestedName, StringComparison.OrdinalIgnoreCase)); suffix++)
        {
            suggestedName = $"{baseName} {suffix}";
        }

        string? name = AskForProfileName("复制清单", suggestedName);
        if (name is null)
            return;

        Perform(() =>
        {
            var copy = store.DuplicateProfile(source, name);
            RefreshProfiles();
            SetStatus($"已复制为「{copy.Name}」，共 {copy.Items.Count} 项。");
        });
    }

    private string? AskForProfileName(string title, string initialName)
    {
        var name = new TextBox { Text = initialName, MaxLength = 60 };
        using var dialog = CreateEditDialog(title, "清单名称", name);
        name.SelectAll();
        return dialog.ShowDialog(this) == DialogResult.OK ? name.Text : null;
    }

    private void DeleteProfile()
    {
        var profile = store.ActiveProfile;
        var answer = MessageBox.Show(this, $"删除清单「{profile.Name}」及其中的启动设置？",
            "删除清单", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2);
        if (answer != DialogResult.Yes)
            return;

        Perform(() =>
        {
            store.RemoveProfile(profile);
            foreach (var item in profile.Items)
                results.Remove(item.Id);
            RefreshProfiles();
            SetStatus($"已删除清单「{profile.Name}」。");
        });
    }

    private void AddPaths(IEnumerable<string> paths)
    {
        if (IsLaunching)
            return;
        Perform(() =>
        {
            var result = store.AddPaths(paths);
            RefreshList(result.Added > 0 ? store.Items[^1].Id : SelectedItem?.Id);
            var reports = new List<string>();
            if (result.Added > 0)
                reports.Add($"已添加 {result.Added} 项");
            if (result.Duplicates > 0)
                reports.Add($"{result.Duplicates} 项已在清单中");
            if (result.Errors.Count > 0)
            {
                reports.Add($"{result.Errors.Count} 项无法添加");
                MessageBox.Show(this, string.Join("\n", result.Errors.Take(8)) +
                    (result.Errors.Count > 8 ? "\n…" : ""), "添加软件",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (reports.Count > 0)
                SetStatus(string.Join(" · ", reports));
        });
    }

    private void RefreshList(Guid? selection = null)
    {
        syncingList = true;
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            itemIcons.Images.Clear();
            for (int index = 0; index < store.Items.Count; index++)
            {
                var item = store.Items[index];
                using var icon = ExtractSmallIcon(item.LaunchPath);
                itemIcons.Images.Add(icon ?? SystemIcons.Application);
                var row = new ListViewItem(item.Name, index)
                {
                    Name = item.Id.ToString("N"),
                    Checked = item.IncludeInGroup,
                    Tag = item,
                    UseItemStyleForSubItems = false
                };
                row.SubItems.Add(item.DelaySeconds == 0 ? "立即" : $"{item.DelaySeconds} 秒");
                row.SubItems.Add("");
                row.SubItems.Add(item.SourcePath);
                RenderResult(row, item);
                list.Items.Add(row);
                if (item.Id == selection)
                {
                    row.Selected = true;
                    row.Focused = true;
                    row.EnsureVisible();
                }
            }
        }
        finally
        {
            list.EndUpdate();
            syncingList = false;
        }

        emptyList.Visible = store.Items.Count == 0;
        list.TabStop = store.Items.Count > 0;
        ResizeColumns();
        UpdateActions();
    }

    private void ResizeColumns()
    {
        if (list.Columns.Count != 4 || list.ClientSize.Width < 1)
            return;
        int width = Math.Max(490, list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth);
        list.Columns[0].Width = width * 29 / 100;
        list.Columns[1].Width = width * 10 / 100;
        list.Columns[2].Width = width * 19 / 100;
        list.Columns[3].Width = width - list.Columns[0].Width - list.Columns[1].Width - list.Columns[2].Width;
    }

    private LauncherItem? SelectedItem =>
        list.SelectedItems.Count == 1 ? list.SelectedItems[0].Tag as LauncherItem : null;

    private void UpdateActions()
    {
        var count = store.Items.Count(item => item.IncludeInGroup);
        launchGroup.Text = IsLaunching ? "取消后续启动" : "启动";
        launchGroup.AccessibleDescription = IsLaunching ? "取消还未发出的启动请求" : "启动当前清单中勾选的软件";
        launchGroup.Enabled = IsLaunching ? !launchCancellation!.IsCancellationRequested : count > 0;
        browseStartMenu.Enabled = browseFiles.Enabled = !IsLaunching;
        profiles.Enabled = addProfile.Enabled = copyProfile.Enabled = renameProfile.Enabled = !IsLaunching;
        removeProfile.Enabled = !IsLaunching && store.Profiles.Count > 1;
        summary.Text = $"{store.Items.Count} 项软件 · {count} 项已勾选   |   拖动行可排序，双击可单独打开";
        int index = list.SelectedIndices.Count == 1 ? list.SelectedIndices[0] : -1;
        bool hasSelection = !IsLaunching && index >= 0;
        bool failed = SelectedItem is { } item && results.TryGetValue(item.Id, out var result) && result.State == LaunchState.Failed;
        launchSelected.Text = failed ? "重试" : "启动所选";
        launchSelected.Enabled = remove.Enabled = setDelay.Enabled = replacePath.Enabled = hasSelection;
        showError.Enabled = failed;
        moveUp.Enabled = hasSelection && index > 0;
        moveDown.Enabled = hasSelection && index < list.Items.Count - 1;
    }

    private void ChangeItemCheck(object? sender, ItemCheckEventArgs e)
    {
        if (syncingList || list.Items[e.Index].Tag is not LauncherItem item)
            return;
        if (IsLaunching)
        {
            e.NewValue = e.CurrentValue;
            return;
        }
        bool included = e.NewValue == CheckState.Checked;
        if (item.IncludeInGroup == included)
            return;

        try
        {
            store.SetIncluded(item, included);
            if (results.TryGetValue(item.Id, out var previous) && previous.State == LaunchState.Skipped)
            {
                results.Remove(item.Id);
                RenderResult(list.Items[e.Index], item);
            }
            UpdateActions();
            SetStatus(item.IncludeInGroup ? $"已将「{item.Name}」加入一键启动。" : $"已取消「{item.Name}」的一键启动。");
        }
        catch (Exception exception)
        {
            e.NewValue = e.CurrentValue;
            ReportError(exception);
        }
    }

    private async Task StartOrCancelBatch()
    {
        if (launchCancellation is { } current)
        {
            current.Cancel();
            UpdateActions();
            SetStatus("正在取消后续启动。");
            return;
        }

        await StartItems(store.Items.Where(item => item.IncludeInGroup).ToArray(), batch: true);
    }

    private async Task StartSelected()
    {
        if (!IsLaunching && SelectedItem is { } item)
            await StartItems([item], batch: false);
    }

    private async Task StartItems(IReadOnlyCollection<LauncherItem> items, bool batch)
    {
        if (IsLaunching || items.Count == 0)
            return;

        using var cancellation = new CancellationTokenSource();
        launchCancellation = cancellation;
        UpdateActions();
        if (batch)
        {
            foreach (var item in store.Items)
                SetResult(item, item.IncludeInGroup ? LaunchState.Queued : LaunchState.Skipped);
        }

        int requested = 0;
        int failed = 0;
        int position = 0;
        try
        {
            foreach (var item in items)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (batch)
                {
                    for (int seconds = item.DelaySeconds; seconds > 0; seconds--)
                    {
                        SetResult(item, LaunchState.Waiting, $"{seconds} 秒后启动");
                        SetStatus($"{position + 1}/{items.Count}  「{item.Name}」将在 {seconds} 秒后启动。");
                        await Task.Delay(TimeSpan.FromSeconds(1), cancellation.Token);
                    }
                }

                cancellation.Token.ThrowIfCancellationRequested();
                SetResult(item, LaunchState.Starting);
                SetStatus($"{position + 1}/{items.Count}  正在启动「{item.Name}」。");
                string? error = await Task.Run(() => TryLaunch(item));
                if (error is null)
                {
                    SetResult(item, LaunchState.Requested);
                    requested++;
                }
                else
                {
                    SetResult(item, LaunchState.Failed, error);
                    failed++;
                }
                position++;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            foreach (var item in items.Skip(position))
                SetResult(item, LaunchState.Cancelled);
        }
        finally
        {
            launchCancellation = null;
            if (!IsDisposed && !exiting)
            {
                UpdateActions();
                int cancelled = items.Count - position;
                SetStatus($"已发送 {requested} 项启动请求 · 失败 {failed} 项" +
                    (cancelled > 0 ? $" · 取消 {cancelled} 项" : ""));
            }
        }
    }

    private static string? TryLaunch(LauncherItem item)
    {
        try
        {
            LauncherStore.Launch(item);
            return null;
        }
        catch (Exception exception)
        {
            return exception.Message;
        }
    }

    private void SetResult(LauncherItem item, LaunchState state, string? detail = null)
    {
        if (IsDisposed || exiting)
            return;
        results[item.Id] = new ItemResult(state, detail);
        if (list.Items[item.Id.ToString("N")] is { } row)
            RenderResult(row, item);
        if (SelectedItem == item)
            UpdateActions();
    }

    private void RenderResult(ListViewItem row, LauncherItem item)
    {
        var result = results.GetValueOrDefault(item.Id);
        var statusCell = row.SubItems[2];
        statusCell.Text = result.State switch
        {
            LaunchState.Queued => "排队中",
            LaunchState.Waiting => result.Detail!,
            LaunchState.Starting => "正在启动",
            LaunchState.Requested => "已发送请求",
            LaunchState.Failed => "启动失败",
            LaunchState.Skipped => "未勾选",
            LaunchState.Cancelled => "已取消",
            _ => "尚未启动"
        };
        statusCell.ForeColor = result.State switch
        {
            LaunchState.Failed => Color.FromArgb(153, 43, 45),
            LaunchState.Requested or LaunchState.Waiting or LaunchState.Starting => Accent,
            _ => Muted
        };
        row.ToolTipText = result.State == LaunchState.Failed
            ? $"{item.SourcePath}\n\n{result.Detail}" : item.SourcePath;
    }

    private void ShowSelectedError()
    {
        if (SelectedItem is { } item && results.TryGetValue(item.Id, out var result) && result.State == LaunchState.Failed)
            MessageBox.Show(this, result.Detail, $"启动失败 · {item.Name}", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    private void ChangeDelay()
    {
        if (SelectedItem is not { } item)
            return;
        var delay = new NumericUpDown
        {
            Minimum = 0,
            Maximum = LauncherStore.MaxDelaySeconds,
            Value = item.DelaySeconds
        };
        using var dialog = CreateEditDialog("设置启动延迟", $"「{item.Name}」启动前等待几秒？", delay,
            "仅在批量启动时生效。0 秒表示立即启动。");
        if (dialog.ShowDialog(this) != DialogResult.OK)
            return;
        Perform(() =>
        {
            store.SetDelay(item, (int)delay.Value);
            RefreshList(item.Id);
            SetStatus($"「{item.Name}」的启动延迟为 {item.DelaySeconds} 秒。");
        });
    }

    private void ReplaceSelectedPath()
    {
        if (SelectedItem is not { } item)
            return;
        using var picker = CreateFilePicker("重新定位软件或快捷方式", multiselect: false);
        if (picker.ShowDialog(this) != DialogResult.OK)
            return;
        Perform(() =>
        {
            store.ReplacePath(item, picker.FileName);
            results.Remove(item.Id);
            RefreshList(item.Id);
            SetStatus($"已更新「{item.Name}」的启动入口。");
        });
    }

    private void DragItem(object? sender, ItemDragEventArgs e)
    {
        if (IsLaunching || e.Button != MouseButtons.Left || e.Item is not ListViewItem { Tag: LauncherItem item })
            return;

        var data = new DataObject(RowDragFormat, item.Id.ToString("N"));
        draggedItem = item;
        try
        {
            list.DoDragDrop(data, DragDropEffects.Move);
        }
        finally
        {
            draggedItem = null;
            HighlightDropRow(null);
        }
    }

    private void UpdateListDrag(object? sender, DragEventArgs e)
    {
        e.Effect = DragDropEffects.None;
        if (IsLaunching)
            return;

        if (draggedItem is not null && e.Data?.GetDataPresent(RowDragFormat, autoConvert: false) == true)
        {
            var destination = LocateDropRow(e);
            HighlightDropRow(destination);
            if (destination is not null && destination.Tag != draggedItem)
                e.Effect = e.AllowedEffect & DragDropEffects.Move;
        }
        else if (e.Data?.GetDataPresent(DataFormats.FileDrop) == true)
        {
            e.Effect = e.AllowedEffect & DragDropEffects.Copy;
        }
    }

    private ListViewItem? LocateDropRow(DragEventArgs e)
    {
        if (list.Items.Count == 0)
            return null;

        var point = list.PointToClient(new Point(e.X, e.Y));
        var row = list.GetItemAt(Math.Clamp(point.X, 0, Math.Max(0, list.ClientSize.Width - 1)), point.Y);
        var last = list.Items[^1];
        if (row is null)
            return point.Y >= last.Bounds.Bottom ? last : null;

        long now = Environment.TickCount64;
        if (now >= nextDragScroll && row.Index < last.Index && point.Y >= list.ClientSize.Height - row.Bounds.Height)
        {
            list.Items[row.Index + 1].EnsureVisible();
            nextDragScroll = now + 150;
        }
        else if (now >= nextDragScroll && row.Index > 0 && row.Index == list.TopItem?.Index)
        {
            list.Items[row.Index - 1].EnsureVisible();
            nextDragScroll = now + 150;
        }

        return row;
    }

    private void DropOnList(object? sender, DragEventArgs e)
    {
        HighlightDropRow(null);
        if (IsLaunching)
            return;

        if (draggedItem is { } item && e.Data?.GetDataPresent(RowDragFormat, autoConvert: false) == true)
        {
            if (LocateDropRow(e) is not { } row || row.Tag == item)
                return;
            Perform(() =>
            {
                store.MoveTo(item, row.Index);
                RefreshList(item.Id);
                SetStatus($"已调整「{item.Name}」的启动顺序。");
            });
        }
        else if (e.Data?.GetData(DataFormats.FileDrop) is string[] paths)
        {
            AddPaths(paths);
        }
    }

    private void HighlightDropRow(ListViewItem? row)
    {
        if (dropHighlight == row)
            return;
        if (dropHighlight is not null)
        {
            foreach (ListViewItem.ListViewSubItem cell in dropHighlight.SubItems)
                cell.BackColor = Color.Empty;
        }
        dropHighlight = row;
        if (dropHighlight is not null)
        {
            foreach (ListViewItem.ListViewSubItem cell in dropHighlight.SubItems)
                cell.BackColor = Color.FromArgb(208, 235, 231);
        }
    }

    private void MoveSelected(int offset)
    {
        if (SelectedItem is not { } item)
            return;
        Perform(() =>
        {
            store.Move(item, offset);
            RefreshList(item.Id);
            SetStatus($"已调整「{item.Name}」的启动顺序。");
        });
    }

    private void RemoveSelected()
    {
        if (SelectedItem is not { } item)
            return;
        Perform(() =>
        {
            store.Remove(item);
            results.Remove(item.Id);
            RefreshList();
            SetStatus($"已从清单移除「{item.Name}」。");
        });
    }

    private void CreateDesktopShortcut()
    {
        Perform(() =>
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrWhiteSpace(desktop))
                throw new IOException("找不到当前用户的桌面目录。");

            var shortcut = DesktopShortcuts.Create(desktop, Program.AppName, Environment.ProcessPath!, "--manage");
            SetStatus($"桌面入口「{Path.GetFileNameWithoutExtension(shortcut)}」已就绪。");
        });
    }

    internal void ShowManager()
    {
        if (IsDisposed || exiting)
            return;
        Show();
        if (WindowState == FormWindowState.Minimized)
            WindowState = FormWindowState.Normal;
        Activate();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.CloseReason == CloseReason.UserClosing && !exiting)
        {
            e.Cancel = true;
            Hide();
        }
        else if (!e.Cancel)
        {
            launchCancellation?.Cancel();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            tray.Visible = false;
            tray.Dispose();
            trayMenu.Dispose();
            itemIcons.Dispose();
        }
        base.Dispose(disposing);
    }

    private void Perform(Action action)
    {
        try
        {
            action();
        }
        catch (Exception exception)
        {
            ReportError(exception);
        }
    }

    private void ReportError(Exception exception)
    {
        SetStatus("操作未完成。");
        MessageBox.Show(this, exception.Message, Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private void SetStatus(string message) => status.Text = message;

    private Form CreateEditDialog(string title, string field, Control editor, string? hint = null)
    {
        var dialog = new Form
        {
            Text = title,
            Icon = Icon,
            Font = Font,
            AutoScaleMode = AutoScaleMode.Dpi,
            AutoScaleDimensions = new SizeF(96, 96),
            ClientSize = new Size(420, hint is null ? 136 : 167),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ShowInTaskbar = false,
            StartPosition = FormStartPosition.CenterParent,
            BackColor = Background,
            ForeColor = Ink
        };
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            Padding = new Padding(18, 12, 12, 8),
            ColumnCount = 1,
            RowCount = 4
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, hint is null ? 0 : 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.Controls.Add(new Label
        {
            Text = field,
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, 0);
        editor.AccessibleName = field;
        editor.Dock = DockStyle.Fill;
        editor.Margin = new Padding(3, 2, 8, 0);
        layout.Controls.Add(editor, 0, 1);
        if (hint is not null)
        {
            var note = TextLabel(hint, 9.5f, Muted);
            note.Anchor = AnchorStyles.Left;
            layout.Controls.Add(note, 0, 2);
        }

        var actions = Row(FlowDirection.LeftToRight, AnchorStyles.Right);
        var cancel = MakeButton("取消", 72);
        var confirm = MakeButton("确定", 78, Accent, Color.White, Accent);
        cancel.DialogResult = DialogResult.Cancel;
        confirm.DialogResult = DialogResult.OK;
        actions.Controls.Add(cancel);
        actions.Controls.Add(confirm);
        layout.Controls.Add(actions, 0, 3);
        dialog.Controls.Add(layout);
        dialog.AcceptButton = confirm;
        dialog.CancelButton = cancel;
        dialog.ActiveControl = editor;
        return dialog;
    }

    private static FlowLayoutPanel Row(FlowDirection direction, AnchorStyles anchor) => new()
    {
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Anchor = anchor,
        FlowDirection = direction,
        WrapContents = false,
        Margin = Padding.Empty
    };

    private static Label TextLabel(string value, float size, Color foreground, FontStyle style = FontStyle.Regular) => new()
    {
        AutoSize = true,
        Text = value,
        Font = new Font("Microsoft YaHei UI", size, style),
        ForeColor = foreground,
        Margin = Padding.Empty
    };

    private static Button MakeButton(string value, int width, Color? background = null,
        Color? foreground = null, Color? border = null)
    {
        var button = new Button
        {
            Text = value,
            Size = new Size(width, 37),
            Margin = new Padding(0, 0, 8, 0),
            FlatStyle = FlatStyle.Flat,
            BackColor = background ?? Color.White,
            ForeColor = foreground ?? Ink,
            UseVisualStyleBackColor = false
        };
        button.FlatAppearance.BorderColor = border ?? Border;
        return button;
    }

    private static Icon? ExtractSmallIcon(string path)
    {
        const uint requestIcon = 0x100;
        const uint smallIcon = 0x1;
        if (SHGetFileInfo(path, 0, out var info, (uint)Marshal.SizeOf<ShellFileInfo>(), requestIcon | smallIcon) == IntPtr.Zero
            || info.Icon == IntPtr.Zero)
            return null;

        try
        {
            using var icon = Icon.FromHandle(info.Icon);
            return (Icon)icon.Clone();
        }
        finally
        {
            DestroyIcon(info.Icon);
        }
    }

    private enum LaunchState { None, Queued, Waiting, Starting, Requested, Failed, Skipped, Cancelled }
    private readonly record struct ItemResult(LaunchState State, string? Detail);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShellFileInfo
    {
        internal IntPtr Icon;
        internal int IconIndex;
        internal uint Attributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        internal string DisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        internal string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, out ShellFileInfo info,
        uint size, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr icon);
}
