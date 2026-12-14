using System.Drawing.Imaging;

namespace DjiMinimap;

internal static class WorkspaceSmoke
{
    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        using var form = new MainWindow();
        form.Show();
        Application.DoEvents();
        form.Exercise();
        form.Close();
    }
}

internal sealed partial class MainWindow
{
    internal void Exercise()
    {
        static void Check(bool ok, string message)
        {
            if (!ok) throw new InvalidOperationException(message);
        }

        // Use the demo and offline grid only. Do not save settings or include credentials in captures.
        source.SelectedIndex = (int)MapSource.Grid;
        key.Clear();
        tdKey.Clear();
        tdNotice.Clear();
        tileTemplate.Clear();
        djiKey.Clear();
        tileAttribution.Clear();
        settingsStatus.Text = "";
        mapMode.SelectedIndex = 1;
        mapShape.SelectedIndex = (int)MapShape.Landscape;
        viewSize.Enabled = true;
        cameraMode.SelectedIndex = 1;
        ResetPreview();
        ShowTime(duration * .25);
        MarkTrim(true);
        ShowTime(duration * .75);
        MarkTrim(false);
        Check(reset.Enabled && trimmedFlight != null, "Trim");
        Jump(true);
        StepFrame(1);
        Check(current > RangeStart, "Step frame");
        Pause();
        var path = Path.Combine(Path.GetTempPath(), "Minimap-UI-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        foreach (var mode in new[] { Appearance.Light, Appearance.Dark })
        foreach (var size in new[] { new Size(720, 480), new Size(1200, 780) })
        {
            appearance.SelectedIndex = (int)mode;
            ClientSize = LogicalToDeviceUnits(size);
            Application.DoEvents();
            foreach (var command in new[] { openSrt, loadMap, save, find, toggle, output, play })
            {
                using var graphics = command.CreateGraphics();
                var parts = command.MeasureContent(graphics);
                Check(!parts.Icon.IsEmpty && !parts.Icon.IntersectsWith(parts.Text), "Icon layout " + command.Text);
                if (command.Text.Length > 0)
                    Check(parts.Text.Left - parts.Icon.Right >= command.LogicalToDeviceUnits(7), "Icon clearance " + command.Text);
            }
            Check(output.Glyph == CommandIcon.Export, "Export icon");
            for (int i = 0; i < pages.Length; i++)
            {
                SelectPage(i);
                Application.DoEvents();
                Check(pages.Count(p => p.Visible) == 1 && pages[i].Visible && tabs[i].Selected, "Tab state");
                Check(!pages[i].HorizontalScroll.Visible, "Horizontal scroll on " + tabs[i].Text);
                Check(preview.Width > 0 && preview.Height > 0 && !timestamp.Bounds.IntersectsWith(markIn.Bounds), "Stage");
                foreach (var entry in destinations.Where(d => d.Page == i && d.Target.Visible))
                {
                    var field = entry.Target;
                    var relative = pages[i].RectangleToClient(field.RectangleToScreen(field.ClientRectangle));
                    Check(relative.Left >= 0 && relative.Right <= pages[i].ClientSize.Width && relative.Width > 0,
                        "Clipped property: " + entry.Title);
                    Check(!string.IsNullOrEmpty(field.AccessibleName), "Unlabelled field");
                }
                using var image = new Bitmap(Width, Height);
                DrawToBitmap(image, new Rectangle(0, 0, Width, Height));
                image.Save(Path.Combine(path, $"{mode}-{size.Width}-{i}.png"), ImageFormat.Png);
            }
            SelectPage(1);
            source.SelectedIndex = (int)MapSource.Tianditu;
            Application.DoEvents();
            Check(tdKey.Visible && tdLayer.Visible && tdLabels.Visible && tdNotice.Visible &&
                !key.Visible && !tileTemplate.Visible && !pages[1].HorizontalScroll.Visible, "Tianditu fields");
            Check(tdKey.UseSystemPasswordChar, "Tianditu key masking");
            source.SelectedIndex = (int)MapSource.Grid;
            Check(!tdKey.Visible && key.Visible, "Restore original providers");
            SelectPage(0);
            Check(mapMode.SelectedIndex == 1 && viewSize.Visible && aircraftPosition.Visible, "Following controls");
            mapMode.Focus();
            mapMode.DroppedDown = true;
            Application.DoEvents();
            Check(mapMode.DroppedDown && mapMode.SelectedIndex == 1, "Map mode list");
            mapMode.DroppedDown = false;
            aircraftPosition.Value = 90;
            aircraftPosition.UpButton();
            Check(aircraftPosition.Value == 95, "Increment aircraft offset");
            aircraftPosition.DownButton();
            Check(aircraftPosition.Value == 90, "Decrement aircraft offset");
            var before = preview.Width;
            ToggleInspector();
            Check(!inspector.Visible && preview.Width > before, "Collapse inspector");
            ToggleInspector();
            Check(preview.Width == before, "Restore inspector");
        }
        SelectPage(3);
        cameraMode.SelectedIndex = 2;
        UpdateGroundDistance();
        Check(!viewRange.Visible && groundDistance.Visible, "Projection fields");
        ClearTrim();
        Check(!reset.Enabled && trimmedFlight == null, "Clear range");
        trimRefresh.Stop();
        using var grid = Maps.Grid(flight, InputCoordinates);
        SelectPage(4);
        resolution.SelectedIndex = 0;
        fitVideo.Checked = true;
        Check(outputDimensions.Text.Contains("512 × 340"), "Landscape dimensions");
        fitVideo.Checked = false;
        Check(outputDimensions.Text.StartsWith("MOV  512 × 512"), "Legacy canvas");
        fitVideo.Checked = true;
        void ExportSample(ExportKind kind, string name, int count, MapShape shape = MapShape.Circle) =>
            WriteFrames(Path.Combine(path, name), kind, 30, 0, count, flight, grid, 512, true, 0, 0, PointF.Empty,
                Smoothing, default, new MapStyle(shape, 12, Color.White, true), false, 8, null, null,
                new Progress<ExportProgress>(), CancellationToken.None);
        ExportSample(ExportKind.Image, "still.png", 1);
        using var stillImage = new Bitmap(Path.Combine(path, "still.png"));
        Check(stillImage.GetPixel(0, 0).A == 0 && stillImage.GetPixel(256, 256).A > 0, "Transparent PNG");
        ExportSample(ExportKind.Sequence, "sequence", 3);
        Check(Directory.GetFiles(Path.Combine(path, "sequence"), "*.png").Length == 3, "PNG sequence");
        if (File.Exists(AlphaVideo.Executable))
            foreach (var shape in Enum.GetValues<MapShape>())
                ExportSample(ExportKind.Video, $"{shape}.mov", 3, shape);
        key.Text = "probe-key";
        tdKey.Text = "probe-tianditu";
        djiKey.Text = "probe-dji";
        tileTemplate.Text = "probe-xyz";
        var project = new ProjectFile(1, "route.srt", "clip.mp4", "camera.json",
            CaptureSettings(credentials: false), 1.25, true, 2, 3.5m, 400m, -5.0);
        string json = System.Text.Json.JsonSerializer.Serialize(project, ProjectJson);
        var restored = System.Text.Json.JsonSerializer.Deserialize<ProjectFile>(json, ProjectJson);
        Check(!json.Contains("probe-") && !json.Contains("Protected"), "Project excludes service credentials");
        Check(restored == project, "Project settings round trip");
        key.Clear();
        tdKey.Clear();
        djiKey.Clear();
        tileTemplate.Clear();
        CheckAttributions(path);
        Console.WriteLine($"Passed at {DeviceDpi} dpi. Captures: {path}");
    }

    private void CheckAttributions(string path)
    {
        byte[] Capture(int page)
        {
            SelectPage(page);
            Application.DoEvents();
            using var image = new Bitmap(preview.Width, preview.Height);
            preview.DrawToBitmap(image, preview.ClientRectangle);
            using var stream = new MemoryStream();
            image.Save(stream, ImageFormat.Png);
            return stream.ToArray();
        }
        var clean = Capture(0);
        var example = Capture(2);
        if (clean.SequenceEqual(example) || !clean.SequenceEqual(Capture(0)))
            throw new InvalidOperationException("Grid attribution preview did not toggle");
        SelectPage(2);
        SetCredit(new(CreditPosition.TopRight, 16, 60, 10, CreditMaterial.Medium));
        if (Credit.Position != CreditPosition.TopRight || Credit.FontSize != 16 || Credit.FillTransparency != 60 ||
            Credit.TextTransparency != 10 || Credit.Material != CreditMaterial.Medium)
            throw new InvalidOperationException("Attribution fields not synchronized");
        SetCredit(AttributionStyle.Default);
        if (Credit != AttributionStyle.Default) throw new InvalidOperationException("Reset attribution");
        foreach (int size in new[] { 512, 768, 1024 })
        foreach (var shape in Enum.GetValues<MapShape>())
        foreach (var material in Enum.GetValues<CreditMaterial>())
        {
            var options = new AttributionStyle(CreditPosition.BottomLeft, 16, 60, 0, material);
            var style = new MapStyle(shape, 12, Color.White, true) { Attribution = options };
            var source = shape switch
            {
                MapShape.Portrait => MapSource.Amap, MapShape.Landscape => MapSource.Tianditu, _ => MapSource.Osm
            };
            string extra = shape == MapShape.Circle ? new string('图', 64) : "";
            using var layer = new AttributionLayer(source, extra, style, false, size, options);
            using var frame = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(frame))
            {
                g.Clear(Color.SlateGray);
                for (int x = 0; x < size; x += 4) g.DrawLine(Pens.Black, x, 0, x, size);
                layer.Draw(g, frame);
            }
            var rect = layer.Bounds;
            float scale = size / 512f;
            int white = 0;
            for (int y = (int)(rect.Top * scale); y < (int)(rect.Bottom * scale); y++)
            for (int x = (int)(rect.Left * scale); x < (int)(rect.Right * scale); x++)
                if (frame.GetPixel(x, y).R > 160) white++;
            if (white < 10 || frame.GetPixel(0, 0).R > 0)
                throw new InvalidOperationException("Credit lettering or clipping failed");
            if (size == 512) frame.Save(Path.Combine(path, $"credit-{shape}-{material}.png"), ImageFormat.Png);
        }
    }
}
