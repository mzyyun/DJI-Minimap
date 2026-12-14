namespace DjiMinimap;

internal sealed partial class MainWindow
{
    private readonly TextBox tdKey = new() { UseSystemPasswordChar = true, PlaceholderText = "只填写密钥值，不含 tk=" };
    private readonly ChoiceBox tdLayer = new();
    private readonly CheckBox tdLabels = new() { Text = "叠加中文注记", Checked = true };
    private readonly TextBox tdNotice = new() { MaxLength = 64, PlaceholderText = "按实际授权填写，如审图号" };
    private bool UsingTianditu => (MapSource)source.SelectedIndex == MapSource.Tianditu;

    private void AddTiandituControls()
    {
        bool Selected() => UsingTianditu;
        Single(1, "天地图服务端密钥 (tk)", tdKey, Selected);
        Single(1, "天地图图层", tdLayer, Selected);
        pages[1].Add(tdLabels, 36, Selected);
        Register(1, "天地图中文注记", tdLabels);
        Single(1, "天地图附加署名", tdNotice, Selected);
        pages[1].Add(Note("按当前航段加载，中文注记额外请求一层。调整取景后按 F5 重新加载。"), 0, Selected);
        tdLayer.SelectionChangeCommitted += async (_, _) => await RefreshMap();
        tdLabels.CheckedChanged += async (_, _) => { if (UsingTianditu) await RefreshMap(); };
        tdKey.KeyDown += async (_, e) =>
        {
            if (e.KeyCode != Keys.Enter) return;
            e.SuppressKeyPress = true;
            await RefreshMap(explicitLoad: true);
        };
        tdNotice.TextChanged += (_, _) =>
        {
            if (map?.Source != MapSource.Tianditu) return;
            // Transfer the same mosaic to the updated metadata without fetching tiles again.
            map = map with { ExtraAttribution = tdNotice.Text.Trim() };
            RefreshCreditPreview();
        };
    }

    private void ShowMapHelp()
    {
        if (UsingTianditu)
            MessageBox.Show(this,
                "登录 https://lbs.tianditu.gov.cn/，在控制台创建服务端应用，取得可调用地图服务的密钥（tk）。\n\n只粘贴密钥值，选择图层，点击「加载底图」。按 Ctrl+S 将密钥加密保存到当前 Windows 账户。\n\n发布前请核实授权、署名及审图号要求。详细步骤见《使用说明.txt》。",
                "天地图设置帮助", MessageBoxButtons.OK, MessageBoxIcon.Information);
        else
            MessageBox.Show(this,
                "在高德开放平台控制台进入「应用管理」，创建应用并添加 Key，服务平台选「Web 服务」。将 Key 粘贴到「底图」页，选择「优先高德」并点击「加载底图」。\n\n完整流程及错误码说明见程序目录中的《使用说明.txt》。",
                "高德设置帮助", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
