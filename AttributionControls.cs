namespace DjiMinimap;

internal sealed partial class MainWindow
{
    private readonly ChoiceBox creditPosition = new();
    private readonly ChoiceBox creditMaterial = new();
    private readonly NumericUpDown creditFont = new() { Minimum = 10, Maximum = 16 };
    private readonly NumericUpDown creditFill = new() { Maximum = 100, Increment = 5 };
    private readonly NumericUpDown creditText = new() { Maximum = 30, Increment = 5 };
    private bool editingCredit;

    private AttributionStyle Credit => new((CreditPosition)creditPosition.SelectedIndex, (int)creditFont.Value,
        (int)creditFill.Value, (int)creditText.Value, (CreditMaterial)creditMaterial.SelectedIndex);

    private void InitializeCredit()
    {
        creditPosition.Items.AddRange(["底部居中", "左下", "右下", "顶部居中", "左上", "右上"]);
        creditMaterial.Items.AddRange(["纯色", "轻度磨砂", "标准磨砂", "强磨砂"]);
        SetCredit(AttributionStyle.Default);
    }

    private void SetCredit(AttributionStyle value)
    {
        editingCredit = true;
        try
        {
            var normalized = value.Normalize();
            creditPosition.SelectedIndex = (int)normalized.Position;
            creditMaterial.SelectedIndex = (int)normalized.Material;
            creditFont.Value = normalized.FontSize;
            creditFill.Value = normalized.FillTransparency;
            creditText.Value = normalized.TextTransparency;
        }
        finally { editingCredit = false; }
        RefreshCreditPreview();
    }

    private void RefreshCreditPreview()
    {
        MapSource? sample = map?.Source == MapSource.Grid && inspectorOpen && activePage == 2
            ? (MapSource)source.SelectedIndex : null;
        string? extra = sample == MapSource.Tianditu ? tdNotice.Text.Trim() : map?.ExtraAttribution;
        preview.SetCredit(Credit, sample, extra);
    }

    private void AddCreditControls()
    {
        Section(2, "地图版权署名");
        Pair(2, "署名位置", creditPosition, "背景材质", creditMaterial);
        Pair(2, "底色透明度 (%)", creditFill, "文字透明度 (%)", creditText);
        var resetCredit = MakeButton("恢复署名默认值");
        Register(2, resetCredit.Text, resetCredit);
        pages[2].Add(Actions(Field(2, "署名字号 (px)", creditFont), resetCredit), 66);
        pages[2].Add(Note("网格上的「示例」仅在外观页预览，不会导出。在线底图按实际来源署名。"), 0);
        tips.SetToolTip(creditFont, "按 512 px 画布设置，导出时随分辨率等比放大。");
        tips.SetToolTip(creditFill, "0% 为不透明底色，100% 不叠加底色。磨砂单独生效。");
        tips.SetToolTip(creditText, "可调范围 0–30%，文字保留至少 70% 不透明度。");
        resetCredit.Click += (_, _) => SetCredit(AttributionStyle.Default);
        void RefreshCredit(object? sender, EventArgs e)
        {
            if (!editingCredit) RefreshCreditPreview();
        }
        creditPosition.SelectedIndexChanged += RefreshCredit;
        creditMaterial.SelectedIndexChanged += RefreshCredit;
        creditFont.ValueChanged += RefreshCredit;
        creditFill.ValueChanged += RefreshCredit;
        creditText.ValueChanged += RefreshCredit;
    }
}
