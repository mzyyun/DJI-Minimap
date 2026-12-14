namespace DjiMinimap;

internal sealed partial class MainWindow
{
    private void BindCommands()
    {
        save.Click += (_, _) => { SaveSettings(); Report(settingsStatus, 2); };
        loadMap.Click += async (_, _) => await RefreshMap(explicitLoad: true);
        output.Click += (_, _) => SelectPage(4);
        toggle.Click += (_, _) => ToggleInspector();
        find.Click += (_, _) => FindCommand();
        activity.Click += (_, _) => SelectPage(activityPage);
        activity.Cursor = Cursors.Hand;
        markIn.Click += (_, _) => MarkTrim(true);
        markOut.Click += (_, _) => MarkTrim(false);
        reset.Click += (_, _) => ClearTrim();
        trimRefresh.Tick += async (_, _) => await RefreshMap(explicitLoad: reloadOnlineFollow);
        preview.MouseDown += (_, _) => preview.Focus();
        preview.DoubleClick += (_, _) => ToggleInspector();
        foreach (var (control, hint) in new (Control, string)[] {
            (openSrt, "打开 SRT  ·  Ctrl+O"), (openMp4, "匹配 MP4  ·  Ctrl+Shift+O"),
            (save, "保存配置  ·  Ctrl+S"), (loadMap, "加载当前底图  ·  F5"), (find, "查找命令和属性  ·  Ctrl+K"),
            (output, "导出设置  ·  Ctrl+E"), (toggle, "显示或隐藏属性面板  ·  Ctrl+B"),
            (play, "播放或暂停  ·  空格"), (markIn, "设为入点  ·  I"), (markOut, "设为出点  ·  O"),
            (reset, "清除入出点  ·  Ctrl+Shift+X"), (seek, "拖动定位，左右键逐帧。右键可跳到入点或出点。") })
            tips.SetToolTip(control, hint);

        void Item(string name, string shortcut, Action action)
        {
            var item = new ToolStripMenuItem(name) { ShortcutKeyDisplayString = shortcut };
            item.Click += (_, _) => action();
            context.Items.Add(item);
        }
        context.ShowImageMargin = false;
        Item("播放 / 暂停", "Space", play.PerformClick);
        Item("上一帧", "←", () => StepFrame(-1));
        Item("下一帧", "→", () => StepFrame(1));
        context.Items.Add(new ToolStripSeparator());
        Item("设为入点", "I", markIn.PerformClick);
        Item("设为出点", "O", markOut.PerformClick);
        Item("跳到入点", "Shift+I", () => Jump(true));
        Item("跳到出点", "Shift+O", () => Jump(false));
        Item("清除入出点", "Ctrl+Shift+X", ClearTrim);
        context.Items.Add(new ToolStripSeparator());
        Item("导出透明 PNG", "Ctrl+Shift+P", () => { SelectPage(4); still.PerformClick(); });
        Item("显示 / 隐藏属性面板", "Ctrl+B", ToggleInspector);
        context.Opening += (_, _) =>
        {
            context.Items[4].Enabled = context.Items[5].Enabled = !loading;
            context.Items[8].Enabled = reset.Enabled;
            context.Items[10].Enabled = still.Enabled;
        };
        seek.ContextMenuStrip = preview.ContextMenuStrip = context;
    }

    private void ToggleInspector()
    {
        if (!inspectorOpen) { SelectPage(activePage); return; }
        inspectorOpen = inspector.Visible = false;
        if (map?.Source == MapSource.Grid) RefreshCreditPreview();
        root.PerformLayout();
        preview.Focus();
    }

    private void Jump(bool start)
    {
        Pause();
        ShowTime(start ? RangeStart : RangeEnd);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (!workspaceReady || closing || context.Visible) return base.ProcessCmdKey(ref msg, keyData);
        if ((keyData & Keys.Modifiers) == Keys.Control && (keyData & Keys.KeyCode) is >= Keys.D1 and <= Keys.D5)
        {
            int index = (int)(keyData & Keys.KeyCode) - (int)Keys.D1;
            SelectPage(index);
            tabs[index].Focus();
            return true;
        }
        switch (keyData)
        {
            case Keys.Control | Keys.Alt | Keys.O: SelectPage(0); openProject.PerformClick(); return true;
            case Keys.Control | Keys.Alt | Keys.S: SelectPage(0); saveProject.PerformClick(); return true;
            case Keys.Control | Keys.O: openSrt.PerformClick(); return true;
            case Keys.Control | Keys.Shift | Keys.O: SelectPage(0); openMp4.PerformClick(); return true;
            case Keys.Control | Keys.S: save.PerformClick(); return true;
            case Keys.Control | Keys.K: FindCommand(); return true;
            case Keys.Control | Keys.B: ToggleInspector(); return true;
            case Keys.Control | Keys.E: SelectPage(4); tabs[4].Focus(); return true;
            case Keys.Control | Keys.Shift | Keys.P: SelectPage(4); still.PerformClick(); return true;
            case Keys.Control | Keys.Shift | Keys.X: ClearTrim(); return true;
            case Keys.F5: loadMap.PerformClick(); return true;
        }
        if (!inspector.ContainsFocus)
        {
            switch (keyData)
            {
                case Keys.I: MarkTrim(true); return true;
                case Keys.O: MarkTrim(false); return true;
                case Keys.Shift | Keys.I: Jump(true); return true;
                case Keys.Shift | Keys.O: Jump(false); return true;
                case Keys.Left when preview.Focused: StepFrame(-1); return true;
                case Keys.Right when preview.Focused: StepFrame(1); return true;
                case Keys.Space when preview.Focused || seek.Focused: play.PerformClick(); return true;
            }
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    private void FindCommand()
    {
        using var dialog = new Form
        {
            Text = "查找命令和属性", StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
            FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false,
            ClientSize = new Size(LogicalToDeviceUnits(430), LogicalToDeviceUnits(336)),
            Font = Font, BackColor = colors.Surface, ForeColor = colors.Text, Padding = new Padding(LogicalToDeviceUnits(12)),
            KeyPreview = true
        };
        var query = new TextBox { PlaceholderText = "输入名称，例如「偏航」或「帧率」", Dock = DockStyle.Top,
            AccessibleName = "搜索命令和属性", BackColor = colors.Field, ForeColor = colors.Text, TabIndex = 0 };
        var list = new ListBox { BorderStyle = BorderStyle.None, Dock = DockStyle.Fill, IntegralHeight = false,
            BackColor = colors.Surface, ForeColor = colors.Text, AccessibleName = "匹配项", TabIndex = 1 };
        dialog.Controls.AddRange([list, query]);
        var entries = new List<(string Title, Action Run)>();
        foreach (var b in new[] { openSrt, openProject, saveProject, loadMap, save, play, markIn, markOut, reset, output })
            if (b.Enabled) entries.Add((b.Text, () => { if (b == openProject || b == saveProject) SelectPage(0); b.PerformClick(); }));
        if (openMp4.Enabled) entries.Add(("匹配 MP4", () => { SelectPage(0); openMp4.PerformClick(); }));
        foreach (var button in new[] { videoExport, still, sequence })
            if (button.Enabled) entries.Add((button.Text, () => { SelectPage(4); button.PerformClick(); }));
        foreach (var entry in destinations)
            entries.Add(($"{pageNames[entry.Page]}   /   {entry.Title}", () =>
            {
                SelectPage(entry.Page);
                if (!entry.Target.Visible || !entry.Target.Enabled)
                {
                    if (entry.Target == viewRange) cameraMode.Focus();
                    else if (entry.Page == 0) mapMode.Focus();
                    else if (entry.Page == 1) source.Focus();
                    activityPage = entry.Page;
                    activity.Text = "「" + entry.Title + "」" + (entry.Page switch
                    {
                        0 => "需先选择跟随模式。",
                        1 when entry.Target == mapX || entry.Target == mapY => "仅在高德全程总览下可用。",
                        1 => UsingTianditu ? "需切换至对应的高德或 OpenStreetMap 服务。" : "需先选择天地图。",
                        3 when entry.Target == viewRange => "需先选择方向扇形。", _ => "当前不可用，请核对导入状态。"
                    });
                    return;
                }
                pages[entry.Page].ScrollControlIntoView(entry.Target);
                entry.Target.Focus();
                if (entry.Target is ComboBox box) box.DroppedDown = true;
            }));
        var filtered = entries;
        Action? selected = null;
        void Filter()
        {
            filtered = entries.Where(x => x.Title.Contains(query.Text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var item in filtered) list.Items.Add(item.Title);
            if (list.Items.Count == 0) list.Items.Add("没有匹配项");
            else list.SelectedIndex = 0;
            list.EndUpdate();
        }
        void Choose()
        {
            if (list.SelectedIndex < 0 || list.SelectedIndex >= filtered.Count) return;
            selected = filtered[list.SelectedIndex].Run;
            dialog.Close();
        }
        query.TextChanged += (_, _) => Filter();
        list.DoubleClick += (_, _) => Choose();
        dialog.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter) Choose();
            else if (e.KeyCode == Keys.Escape) dialog.Close();
            else if (e.KeyCode is Keys.Up or Keys.Down && filtered.Count > 0)
                list.SelectedIndex = Math.Clamp(list.SelectedIndex + (e.KeyCode == Keys.Up ? -1 : 1), 0, filtered.Count - 1);
            else return;
            e.SuppressKeyPress = true;
        };
        dialog.Shown += (_, _) => { NativeTheme.Apply(dialog, colors.Dark); query.Focus(); };
        Filter();
        dialog.ShowDialog(this);
        selected?.Invoke();
    }
}

internal sealed class WorkspaceMenuRenderer(Palette colors) : ToolStripSystemRenderer
{
    protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
    {
        using var brush = new SolidBrush(e.Item.Selected ? colors.Hover : colors.Surface);
        e.Graphics.FillRectangle(brush, new Rectangle(Point.Empty, e.Item.Size));
    }

    protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
    {
        e.TextColor = colors.Text;
        base.OnRenderItemText(e);
    }
}
