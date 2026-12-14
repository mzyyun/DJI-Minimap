using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DjiMinimap;

internal sealed partial class MainWindow
{
    private readonly CheckBox alignVideo = new() { Text = "叠加原视频预览" };
    private readonly ChoiceBox overlayPlacement = new();
    private readonly Label videoPreviewStatus = Note();
    private string? matchedVideo;
    private CancellationTokenSource? videoPreviewRequest;
    private double wantedVideoTime;
    private bool wantedPlayback;
    private double? lastQueuedTime;
    private bool lastQueuedPlayback;

    private void InitializeOverlayPlacement()
    {
        overlayPlacement.Items.AddRange(["左下", "右下", "左上", "右上", "自定义"]);
        overlayPlacement.SelectedIndex = 0;
        overlayPlacement.SelectedIndexChanged += (_, _) => preview.SetOverlayPlacement(overlayPlacement.SelectedIndex);
        preview.OverlayMoved += () => overlayPlacement.SelectedIndex = 4;
    }

    private void AddVideoAlignment()
    {
        pages[0].Add(alignVideo, 36, () => matchedVideo is not null);
        Single(0, "小地图位置", overlayPlacement, () => matchedVideo is not null && alignVideo.Checked);
        tips.SetToolTip(overlayPlacement, "选择四角预设，也可在视频画面上拖动小地图。");
        pages[0].Add(videoPreviewStatus, 0, () => matchedVideo is not null && alignVideo.Checked);
        Register(0, alignVideo.Text, alignVideo);
        tips.SetToolTip(alignVideo, "原视频与小地图共用时间轴。调整「航迹延后」核对对齐。");
        alignVideo.CheckedChanged += (_, _) =>
        {
            StopVideoPreview();
            pages[0].Reflow();
            RequestVideoPreview(current);
        };
    }

    private void SetMatchedVideo(string? path)
    {
        StopVideoPreview();
        matchedVideo = path;
        pages[0].Reflow();
    }

    private void StopVideoPreview()
    {
        var active = videoPreviewRequest;
        videoPreviewRequest = null;
        active?.Cancel();
        lastQueuedTime = null;
        preview.ClearVideo();
        videoPreviewStatus.Text = "";
    }

    private void RequestVideoPreview(double time)
    {
        preview.VideoOffset = (double)offset.Value;
        if (restoringProject || !alignVideo.Checked || matchedVideo is not { } path || closing) return;
        if (!File.Exists(AlphaVideo.Executable))
        {
            videoPreviewStatus.Text = "缺少 ffmpeg\\ffmpeg.exe，无法预览原视频。";
            return;
        }
        bool playing = timer.Enabled;
        if (lastQueuedTime is double previous && playing == lastQueuedPlayback &&
            Math.Abs(previous - time) < (playing ? 1d / VideoPreviewDecoder.Rate : .00001)) return;
        wantedVideoTime = time;
        wantedPlayback = playing;
        lastQueuedTime = time;
        lastQueuedPlayback = playing;
        if (videoPreviewRequest is not null) return;
        var request = new CancellationTokenSource();
        videoPreviewRequest = request;
        _ = RunVideoPreview(path, request);
    }

    private async Task RunVideoPreview(string path, CancellationTokenSource request)
    {
        VideoPreviewDecoder? decoder = null;
        bool streaming = false;
        var token = request.Token;
        var buffer = new byte[VideoPreviewDecoder.Width * VideoPreviewDecoder.Height * 4];
        try
        {
            while (videoPreviewRequest == request)
            {
                double target = wantedVideoTime;
                bool playing = wantedPlayback;
                if (!playing)
                {
                    await Task.Delay(45, token);
                    if (target != wantedVideoTime || playing != wantedPlayback) continue;
                }
                if (decoder is null || !playing || !streaming || Math.Abs(decoder.NextTime - target) > .35)
                {
                    decoder?.Dispose();
                    // At duration, seek inside the final frame.
                    double seekTime = Math.Clamp(target, 0, Math.Max(0, duration - .05));
                    decoder = new VideoPreviewDecoder(path, seekTime, playing);
                    streaming = playing;
                }
                if (playing && decoder.NextTime > target + .025)
                {
                    await Task.Delay(30, token);
                    continue;
                }
                double decodedTime;
                do { decodedTime = await decoder.Read(buffer, token); }
                while (playing && decoder.NextTime <= target);
                if (videoPreviewRequest != request || closing) return;
                if ((playing && wantedPlayback && Math.Abs(wantedVideoTime - decodedTime) < .35) ||
                    (!wantedPlayback && !playing && target == wantedVideoTime))
                {
                    preview.SetVideo(buffer, decodedTime);
                    videoPreviewStatus.Text = playing ? "视频对齐预览 · 静音 · 约 12 fps" : "视频对齐预览 · 使用「航迹延后」微调";
                }
                if (!playing && target == wantedVideoTime && !wantedPlayback) break;
                if (playing && wantedPlayback)
                    await Task.Delay(TimeSpan.FromSeconds(1d / VideoPreviewDecoder.Rate), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            if (videoPreviewRequest == request && !closing)
            {
                if (ex is not EndOfStreamException || !wantedPlayback)
                {
                    preview.ClearVideo();
                    videoPreviewStatus.Text = "原视频预览失败，请确认 FFmpeg 支持该 MP4。";
                }
            }
        }
        finally
        {
            decoder?.Dispose();
            if (videoPreviewRequest == request) videoPreviewRequest = null;
            request.Dispose();
        }
    }
}

internal sealed partial class Preview
{
    private Bitmap? videoFrame;
    private RectangleF videoBounds, overlayBounds;
    private PointF? dragOffset;
    private Point dragStart;
    private bool draggingOverlay;
    private int placement;
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal PointF CustomOverlayPosition { get; set; } = new(.025f, .85f);
    internal event Action? OverlayMoved;

    internal void SetOverlayPlacement(int preset)
    {
        placement = preset;
        Invalidate();
    }

    private RectangleF PositionOverlay(RectangleF video, SizeF source)
    {
        videoBounds = video;
        overlayBounds = VideoOverlayGeometry.Place(video, source, placement, CustomOverlayPosition);
        return overlayBounds;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left || e.Clicks != 1 || videoFrame is null || !overlayBounds.Contains(e.Location))
            return;
        Focus();
        dragStart = e.Location;
        dragOffset = new(e.X - overlayBounds.X, e.Y - overlayBounds.Y);
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragOffset is not { } offset)
        {
            Cursor = videoFrame is not null && overlayBounds.Contains(e.Location) ? Cursors.SizeAll : Cursors.Default;
            return;
        }
        var threshold = SystemInformation.DragSize;
        if (Math.Abs(e.X - dragStart.X) < threshold.Width / 2 &&
            Math.Abs(e.Y - dragStart.Y) < threshold.Height / 2 && !draggingOverlay)
            return;
        draggingOverlay = true;
        Cursor = Cursors.Hand;
        CustomOverlayPosition = VideoOverlayGeometry.Position(videoBounds, overlayBounds.Size,
            new PointF(e.X - offset.X, e.Y - offset.Y));
        SetOverlayPlacement(4);
        OverlayMoved?.Invoke();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && dragOffset.HasValue) Capture = false;
        base.OnMouseUp(e);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        if (!Capture)
        {
            dragOffset = null;
            draggingOverlay = false;
            Cursor = Cursors.Default;
        }
        base.OnMouseCaptureChanged(e);
    }
    private double videoTime;
    internal double VideoOffset;

    internal void ClearVideo()
    {
        videoFrame?.Dispose();
        videoFrame = null;
        if (dragOffset.HasValue) Capture = false;
        Cursor = Cursors.Default;
        Invalidate();
    }

    internal void SetVideo(byte[] pixels, double time)
    {
        videoFrame ??= new Bitmap(VideoPreviewDecoder.Width, VideoPreviewDecoder.Height, PixelFormat.Format32bppRgb);
        var bounds = new Rectangle(Point.Empty, videoFrame.Size);
        var data = videoFrame.LockBits(bounds, ImageLockMode.WriteOnly, PixelFormat.Format32bppRgb);
        try
        {
            for (int y = 0; y < bounds.Height; y++)
                Marshal.Copy(pixels, y * bounds.Width * 4, data.Scan0 + y * data.Stride, bounds.Width * 4);
        }
        finally { videoFrame.UnlockBits(data); }
        videoTime = time;
        Invalidate();
    }

    private RectangleF DrawVideo(Graphics g)
    {
        if (videoFrame is null) return RectangleF.Empty;
        float scale = Math.Min((float)ClientSize.Width / videoFrame.Width, (float)ClientSize.Height / videoFrame.Height);
        float width = videoFrame.Width * scale, height = videoFrame.Height * scale;
        var target = new RectangleF((ClientSize.Width - width) / 2, (ClientSize.Height - height) / 2, width, height);
        if (width > 0 && height > 0) g.DrawImage(videoFrame, target);
        return target;
    }
}
