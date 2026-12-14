using DjiMinimap;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

static void Validate(Size client, params Rectangle[] items)
{
    var surface = new Rectangle(Point.Empty, client);
    var visible = items.Where(i => i.Width > 0).ToList();
    for (int i = 0; i < visible.Count; i++)
    {
        Require(surface.Contains(visible[i]), $"Outside {client}: {visible[i]}");
        foreach (var other in visible.Skip(i + 1))
            Require(!visible[i].IntersectsWith(other), $"Overlap {visible[i]} / {other} at {client}");
    }
}

int layouts = 0;
foreach (int dpi in new[] { 96, 120, 144, 168, 192, 240, 288 })
foreach (int width in new[] { 680, 720, 800, 960, 974, 975, 976, 1024, 1200, 1366, 1920, 2560 })
foreach (int height in new[] { 420, 540, 680, 780, 1080 })
foreach (bool open in new[] { true, false })
foreach (int tasks in new[] { 0, 1, 2 })
{
    var size = new Size(width * dpi / 96, height * dpi / 96);
    var shell = WorkspaceGeometry.Fit(size, dpi, open, tasks);
    Validate(size, shell.Toolbar, shell.Inspector, shell.Stage, shell.Footer);
    var stage = StageGeometry.Fit(shell.Stage.Size, dpi);
    Validate(shell.Stage.Size, stage.FileName, stage.Format, stage.Preview, stage.Seek, stage.Play, stage.Time,
        stage.In, stage.Out, stage.Reset, stage.Range);
    Require(stage.Time.Width >= 210 * dpi / 96 && stage.Preview.Height >= 40 * dpi / 96, "Transport too narrow");
    layouts++;
}
Console.WriteLine($"{layouts} layout cases passed.");

foreach (var surface in new[] { Color.FromArgb(35,36,39), Color.FromArgb(248,249,251) })
for (int i = 0; i < 4096; i++)
{
    Color accent = Contrast.Legible(Color.FromArgb(i / 256 * 17, i / 16 % 16 * 17, i % 16 * 17), surface, 3.2);
    Require(Contrast.Ratio(accent, surface) >= 3, "Accent contrast");
    Require(Math.Max(Contrast.Ratio(accent, Color.Black), Contrast.Ratio(accent, Color.White)) >= 4.5, "Text contrast");
}
Console.WriteLine("8192 accent and surface pairs passed.");

var frame = new CameraFrame(0, 0, -90, 0, 0, 100, 1, 1);
Require(CameraOverlay.FarthestGroundDistance(frame, 90, 90) is double far && Math.Abs(far - Math.Sqrt(2) * 100) < .01, "Nadir projection");
Require(CameraOverlay.CalibrationOffset(179, -179) == 2, "Calibration across north");
Require(new ExportProgress(600, 1200, TimeSpan.FromSeconds(60)).Describe(ExportKind.Video).Contains("50%"), "Export progress");
var flight = args.Length == 0 ? Flight.Demo() : Flight.Parse(File.ReadAllText(args[0]));
var sliced = flight.Slice(.25 * flight.Duration, .75 * flight.Duration);
Require(sliced.Samples.Length < flight.Samples.Length && sliced.Samples[0].Time == .25 * flight.Duration &&
    sliced.Samples[^1].Time == .75 * flight.Duration, "Clip boundary");
foreach (var shape in Enum.GetValues<MapShape>())
foreach (bool up in new[] { true, false })
foreach (float rear in new[]{0f, .5f, 1f})
{
    var style = new MapStyle(shape, 2, Color.White, true);
    var camera = new FollowCamera(up, style, rear);
    for (int heading = 0; heading < 360; heading++)
    {
        var pose = camera.Place(new PointF(10, 20), new PointF(256, 256), heading);
        Require(Math.Abs(pose.Anchor.X - 256) <= style.SafeHalfExtent.Width + .01 &&
            Math.Abs(pose.Anchor.Y - 256) <= style.SafeHalfExtent.Height + .01, "Rear offset");
    }
}
Console.WriteLine($"Route ({flight.Samples.Length} samples), clipping, projection, calibration, offset and progress passed.");

if (args.Length > 1)
{
    var metadata = VideoInfo.Read(args[1]);
    Require(metadata.Duration > 0 && metadata.Fps is > 0, "Video metadata");
    Console.WriteLine($"Matched MP4 duration={metadata.Duration:F3}s, fps={metadata.Fps:F6}");
}

// Exercise the contents of each button, including very wide text and icon-only commands.
int commandCases = 0, previewCases = 0;
foreach (int dpi in new[] { 96, 115, 120, 144, 168, 192, 240, 288 })
{
    int D(int n) => (int)Math.Round(n * dpi / 96d);
    foreach (var (width, textWidth) in new[] { (108, 62), (100, 58), (78, 31), (36, 0), (94, 31), (130, 99) })
    foreach (int extra in new[] { 0, 4, 12, 80 })
    {
        var size = new Size(D(width), D(32));
        var button = ButtonContent.Fit(size, dpi, textWidth == 0 ? 0 : D(textWidth + extra), true);
        Validate(size, button.Icon, button.Text);
        if (textWidth > 0 && !button.Icon.IsEmpty)
            Require(button.Text.Left - button.Icon.Right >= D(7), "Command label touches icon");
        if (extra == 0) Require(!button.Icon.IsEmpty, "Normal command lost its icon");
        if (textWidth > 0) Require(button.Text.Width > 0, "Label lost when short on space");
        commandCases++;
    }
    foreach (var shape in Enum.GetValues<MapShape>())
    foreach (var client in new[] { new Size(1587, 806), new Size(890, 570), new Size(370, 630), new Size(1920, 1080) })
    {
        var content = MapStyle.BoundsFor(shape);
        var result = PreviewGeometry.Fit(client, dpi, content);
        var src = result.Source;
        var dest = result.Destination;
        Require(new RectangleF(0, 0, 512, 512).Contains(src) &&
            src.Contains(RectangleF.Inflate(content, 7, 7)), "Preview clipped border or padded beyond frame");
        Require(Math.Abs(dest.Width / src.Width - dest.Height / src.Height) < .001f, "Distorted preview");
        Require(dest.Left >= 0 && dest.Top >= 0 && dest.Right <= client.Width && dest.Bottom <= client.Height,
            "Preview exceeds viewport");
        Require(Math.Abs(dest.Left - (client.Width - dest.Right)) < .01f &&
            Math.Abs(dest.Top - (client.Height - dest.Bottom)) < .01f, "Off-center preview");
        Require(Math.Abs(Math.Min(dest.Left, dest.Top) - 12 * dpi / 96f) < .01f, "Wasted preview space");
        if (shape == MapShape.Landscape && client.Width == 1587)
        {
            float gain = dest.Width / (client.Height - 24 * dpi / 96f);
            Require(gain > 1.50f && gain < 1.51f, "Landscape still fits transparent square");
        }
        previewCases++;
    }
}
Console.WriteLine($"{commandCases} toolbar and {previewCases} preview layout cases passed.");

foreach ((int size, int shortSide) in new[] { (512, 340), (768, 510), (1024, 680) })
{
    var pixels = new byte[size * size * 4];
    new Random(size).NextBytes(pixels);
    var pin = System.Runtime.InteropServices.GCHandle.Alloc(pixels, System.Runtime.InteropServices.GCHandleType.Pinned);
    try
    {
        foreach (var shape in Enum.GetValues<MapShape>())
        foreach (bool fit in new[] { false, true })
        {
            Rectangle crop = VideoFrame.Crop(size, shape, fit);
            int w = fit && shape == MapShape.Portrait ? shortSide : size;
            int h = fit && shape == MapShape.Landscape ? shortSide : size;
            Require(crop == new Rectangle((size - w) / 2, (size - h) / 2, w, h), $"Unexpected crop {shape} {size}");
            if (fit)
            {
                var preview = PreviewGeometry.Fit(new Size(800, 600), 96, MapStyle.BoundsFor(shape));
                Require(crop.Width * preview.Source.Height == crop.Height * preview.Source.Width, "Preview aspect mismatch");
            }
            var command = VideoFrame.Arguments(crop.Size, 60000d / 1001, "out.mov");
            Require(command.Contains($"{w}x{h}") && command.Contains("60000/1001") && command.Contains("yuva444p10le"),
                "Wrong MOV parameters");
            var result = new byte[w * h * 4];
            foreach (int sign in new[] { 1, -1 })
            {
                IntPtr origin = IntPtr.Add(pin.AddrOfPinnedObject(), sign == 1 ? 0 : (size - 1) * size * 4);
                VideoFrame.CopyBgra(origin, sign * size * 4, crop, result);
                for (int y = 0; y < h; y++)
                {
                    int sourceRow = sign == 1 ? y + crop.Y : size - 1 - (y + crop.Y);
                    var expected = pixels.AsSpan((sourceRow * size + crop.X) * 4, w * 4);
                    Require(expected.SequenceEqual(result.AsSpan(y * w * 4, w * 4)), "MOV pixels or alpha changed");
                }
            }
        }
    }
    finally { pin.Free(); }
}
Console.WriteLine("MOV sizing, encoding arguments and 48 BGRA crops passed.");

int creditCases = 0;
foreach (var shape in Enum.GetValues<MapShape>())
foreach (var position in Enum.GetValues<CreditPosition>())
foreach (bool headingUp in new[] { true, false })
foreach (bool north in new[] { true, false })
foreach (int width in new[] { 70, 156, 198, 245, 272 })
foreach (int height in new[] { 20, 32, 56, 86, 120 })
{
    var map = new MapStyle(shape, 12, Color.White, north);
    var options = AttributionStyle.Default with { Position = position };
    var box = options.Place(map, new SizeF(width, height), headingUp);
    Require(RectangleF.Inflate(map.Bounds, -12, -12).Contains(box), $"Credit exceeds {shape} at {position}: {box}");
    if (shape == MapShape.Circle)
    {
        foreach (float x in new[] {box.Left, box.Right})
        foreach (float y in new[] {box.Top, box.Bottom})
            Require(Math.Pow(x - 256, 2) + Math.Pow(y - 256, 2) <= Math.Pow(map.ShortRadius - 12, 2), "Credit outside circle");
    }
    if (north && !headingUp)
        Require(!box.IntersectsWith(new RectangleF(244, map.Bounds.Top + 12, 24, 34)), "Credit intersects fixed north");
    if (north && headingUp)
    {
        float orbit = AttributionStyle.NorthRadius(map.ShortRadius - 45, box);
        for (int degree = 0; degree < 360; degree++)
        {
            PointF offset = FollowCamera.Direction(degree, orbit);
            float x = 256 + offset.X, y = 256 + offset.Y;
            Require(Math.Pow(x - Math.Clamp(x, box.Left, box.Right), 2) +
                Math.Pow(y - Math.Clamp(y, box.Top, box.Bottom), 2) >= 13 * 13, "Credit intersects rotating north");
        }
    }
    creditCases++;
}
var invalid = new AttributionStyle((CreditPosition)99, 0, -3, 300, (CreditMaterial)99).Normalize();
Require(invalid.FontSize == 10 && invalid.FillTransparency == 0 && invalid.TextTransparency == 30 &&
    invalid.Position == CreditPosition.BottomCenter && invalid.Material == CreditMaterial.Plain, "Invalid settings not normalized");
var sampleCredit = new AttributionStyle(CreditPosition.TopRight, 15, 65, 20, CreditMaterial.Strong);
Require(System.Text.Json.JsonSerializer.Deserialize<AttributionStyle>(
    System.Text.Json.JsonSerializer.Serialize(sampleCredit)) == sampleCredit, "Credit settings roundtrip");
Require(AttributionStyle.Alpha(0) == 255 && AttributionStyle.Alpha(100) == 0 &&
    AttributionStyle.Alpha(30) >= 178 && sampleCredit.BlurStep > 0, "Credit opacity or material");
Console.WriteLine($"{creditCases} credit layouts, compass clearance, style validation and serialization passed.");

Require((int)MapSource.Grid == 3 && (int)MapSource.Tianditu == 4, "Settings provider compatibility");
Require(MapCredit.Text(MapSource.Grid) == "" &&
    MapCredit.Text(MapSource.Grid, MapSource.Auto).Contains("示例") &&
    MapCredit.Text(MapSource.Grid, MapSource.Tianditu).Contains("示例 · © 天地图") &&
    MapCredit.Text(MapSource.Tianditu) == "© 天地图" &&
    MapCredit.Text(MapSource.Osm, MapSource.Tianditu) == "© OpenStreetMap contributors", "Attribution selection");
const string secret = "fake_secret";
var vector = new TiandituSource(secret, TiandituLayer.Vector, true);
var photo = new TiandituSource(secret, TiandituLayer.Imagery, true);
Require(vector.Layers.SequenceEqual(["vec", "cva"]) && photo.Layers.SequenceEqual(["img", "cia"]) &&
    new TiandituSource(secret, TiandituLayer.Imagery, false).Layers.SequenceEqual(["img"]), "Tianditu layers");
foreach (string key in new[] { " ", "tk=fake_secret", "fake_secret&other=1" })
{
    try { _ = new TiandituSource(key, TiandituLayer.Vector, true); throw new Exception("Bad key accepted"); }
    catch (ArgumentException ex) { Require(!ex.Message.Contains(secret), "Key echoed"); }
}
foreach (var shape in Enum.GetValues<MapShape>())
foreach (int diameter in new[] { 0, 250, 500, 1000 })
{
    var style = new MapStyle(shape, 2, Color.White, true);
    float radius = style.CoverageRadius * 2 + FollowCurve.MaximumCorrection;
    var (view, tiles, _) = TiandituSource.Plan(flight, CoordinateSystem.Wgs84, shape, diameter, radius);
    var osm = new MapView(flight, CoordinateSystem.Wgs84, MapSource.Osm, diameter, overviewShape: shape);
    Require(view.Zoom is >= 1 and <= 18 && view.X == osm.X && view.Y == osm.Y &&
        view.Scale == 256 * (1 << view.Zoom) && Coverage.FitsCanvas(OsmCoverage.Bounds(tiles)), "Tianditu projection");
    var points = diameter == 0 ? new[] { (view.X * view.Scale, view.Y * view.Scale) } : view.NativeRoute().ToArray();
    double reach = diameter == 0 ? view.OverviewNativeSize * .5 : radius / view.RasterScale;
    foreach (var (x, y) in points)
    foreach (double dx in new[] { -reach, reach - 1e-6 })
    foreach (double dy in new[] { -reach, reach - 1e-6 })
        Require(tiles.Contains(((int)Math.Floor((x + dx) / 256), (int)Math.Floor((y + dy) / 256))),
            "Tianditu viewport not covered");
}
var transport = new TileFixture();
using var tileClient = new HttpClient(transport);
foreach (var source in new[] { vector, photo })
foreach (var layer in source.Layers)
{
    transport.Data = layer == "img" ? [255, 216, 255] : [137, 80, 78, 71, 13, 10, 26, 10];
    var data = await source.Fetch(tileClient, layer, 12, -1, 789, CancellationToken.None);
    Require(data.SequenceEqual(transport.Data) &&
        transport.Request == $"https://t0.tianditu.gov.cn/{layer}_w/wmts?SERVICE=WMTS&REQUEST=GetTile&VERSION=1.0.0&LAYER={layer}&STYLE=default&TILEMATRIXSET=w&FORMAT=tiles&TILEMATRIX=12&TILEROW=789&TILECOL=4095&tk={secret}",
        "Tianditu WMTS URL or data");
}
foreach (var status in new[] { 200, 401, 403, 429, 503 })
{
    transport.Status = (System.Net.HttpStatusCode)status;
    transport.Data = System.Text.Encoding.UTF8.GetBytes($"<error>{secret}</error>");
    try { await vector.Fetch(tileClient, "vec", 10, 32, 43, CancellationToken.None); throw new Exception("Accepted error tile"); }
    catch (InvalidDataException ex)
    {
        Require(!ex.Message.Contains(secret) && (status == 200 || ex.Message.Contains(status.ToString())), "Error handling");
    }
}
Console.WriteLine("Grid preview/export attribution, Tianditu coverage, WMTS request and simulated responses passed.");

foreach (var provider in new[] { MapSource.Amap, MapSource.Osm, MapSource.Tianditu })
foreach (int meters in new[] { 0, 50, 500, 1000, 50000 })
{
    var automatic = new MapView(flight, CoordinateSystem.Wgs84, provider, meters);
    var lower = new MapView(flight, CoordinateSystem.Wgs84, provider, meters, detail: -1);
    var higher = new MapView(flight, CoordinateSystem.Wgs84, provider, meters, detail: 1);
    var reduced = new MapView(flight, CoordinateSystem.Wgs84, provider, meters, zoomReduction: 1, detail: 1);
    Require(lower.Zoom <= automatic.Zoom && higher.Zoom >= automatic.Zoom && reduced.Zoom <= higher.Zoom,
        "Detail level ordering");
    Require(lower.RouteScale == automatic.RouteScale && higher.RouteScale == automatic.RouteScale &&
        reduced.RouteScale == automatic.RouteScale, "Detail changed framing");
}
Console.WriteLine("Custom viewport and tile detail preserve projection and framing.");

var fastCenter = FollowTrack.StabilizeCenter(PointF.Empty, new PointF(500, 0), .05, 24, FollowTrack.RearFollowSpeed);
Require(fastCenter.X >= 472, "Fast movement must not accumulate unbounded camera lag");
foreach (var shape in Enum.GetValues<MapShape>())
foreach (bool headingUp in new[] { false, true })
{
    var style = new MapStyle(shape, 2, Color.White, true);
    var camera = new FollowCamera(headingUp, style, 1);
    var view = new MapView(flight, CoordinateSystem.Wgs84, MapSource.Grid, 50);
    var route = view.Route();
    var center = new PointF(256, 256);
    var follow = new FollowTrack(route, flight.Samples, view.PixelsPerMeter, camera, style, center, false, 24);
    for (int i = 0; i < route.Length - 1; i++)
    foreach (float fraction in new[] { 0f, .5f, 1f })
    {
        var marker = FollowCurve.Interpolate(route[i], route[i + 1], fraction);
        var pose = follow.Pose(camera, marker, center, i, i + 1, fraction);
        Require(FollowPan.ContainsOffset(style, new PointF(pose.Anchor.X - 256, pose.Anchor.Y - 256)),
            "Aircraft clipped in custom 50 m viewport");
    }
}
Console.WriteLine("Tight custom viewport tracking passed.");

// The paused viewport is preserved even when an aircraft could leave it.
var limitStyle = new MapStyle(MapShape.Landscape, 2, Color.White, true);
var limitCamera = new FollowCamera(false, limitStyle, .9f);
var limitCenter = new PointF(256, 256);
var limitRoute = new[] { new PointF(0, 0), new PointF(500, 0), new PointF(500, -400) };
var limitSamples = flight.Samples.Take(3).Select((sample, i) => sample with { Time = i }).ToArray();
var limitedTrack = new FollowTrack(limitRoute, limitSamples, 1, limitCamera, limitStyle, limitCenter, true, 4);
var beforeLimit = limitedTrack.Pose(limitCamera, limitRoute[0], limitCenter, 0, 1, 0);
var outsideMarker = new PointF(1000, 1000);
var sameFrame = limitedTrack.Pose(limitCamera, outsideMarker, limitCenter, 0, 1, 0);
Require(sameFrame.ViewCenter == beforeLimit.ViewCenter, "Aircraft visibility must not override route limits");
var diagonal = new FollowPan([new PointF(0, 0), new PointF(400, 400)], limitStyle);
var stop = diagonal.Move(PointF.Empty, new PointF(400, 400), 0);
Require(stop.X > 240 && stop.X < 260 && stop.X == stop.Y, "Use the forward edge of a rectangular viewport");

var altitudeFlight = Flight.Parse("""
1
00:00:00,000 --> 00:00:01,000
[latitude: 30] [longitude: 120] [rel_alt: 50.0 abs_alt: 1000]
2
00:00:01,000 --> 00:00:02,000
[latitude: 30.001] [longitude: 120] [rel_alt: 200]
3
00:00:02,000 --> 00:00:03,000
[latitude: 30.002] [longitude: 120] [abs_alt: 999]
""");
Require(altitudeFlight.Samples[0].RelativeAltitude == 50 && altitudeFlight.Samples[2].RelativeAltitude is null &&
    altitudeFlight.Slice(.5, 1.5).Samples[0].RelativeAltitude == 125, "Relative altitude parsing and clipping");
var zoomSamples = Enumerable.Range(0, 50).Select(i => new Sample(i * .25, 120, 30, i < 4 ? 50 : 200)).ToArray();
var zoomRoute = zoomSamples.Select(_ => PointF.Empty).ToArray();
var zoomCamera = new FollowCamera(false, limitStyle, 0, true);
var zoomTrack = new FollowTrack(zoomRoute, zoomSamples, 1, zoomCamera, limitStyle, limitCenter, true);
var nearPose = zoomTrack.Pose(zoomCamera, PointF.Empty, limitCenter, 2, 3, .5f);
var transitionPose = zoomTrack.Pose(zoomCamera, PointF.Empty, limitCenter, 3, 4, .5f);
var farPose = zoomTrack.Pose(zoomCamera, PointF.Empty, limitCenter, 48, 49, .5f);
Require(nearPose.Scale == 2 && transitionPose.Scale < 2 && transitionPose.Scale > .5f &&
    !transitionPose.Wide && farPose.Wide && farPose.Scale is >= .5f and < .53f &&
    FollowTrack.AltitudeScale(null) == 1, "Altitude smoothing, limits and detail threshold");
Console.WriteLine($"Altitude zoom passed. SRT relative altitude samples: {flight.Samples.Count(s => s.RelativeAltitude.HasValue)}.");

var videoViewport = new RectangleF(20, 40, 960, 540);
var overlaySource = new SizeF(490, 320);
var leftBottom = VideoOverlayGeometry.Place(videoViewport, overlaySource, 0, PointF.Empty);
var rightTop = VideoOverlayGeometry.Place(videoViewport, overlaySource, 3, PointF.Empty);
Require(videoViewport.Contains(leftBottom) && videoViewport.Contains(rightTop) &&
    leftBottom.Left < rightTop.Left && leftBottom.Top > rightTop.Top, "Video overlay presets");
var customPosition = VideoOverlayGeometry.Position(videoViewport, leftBottom.Size, new PointF(-50, 900));
Require(customPosition == new PointF(0, 1), "Drag must stay within the video");
var resizedVideo = new RectangleF(10, 15, 480, 270);
var resizedOverlay = VideoOverlayGeometry.Place(resizedVideo, overlaySource, 4, customPosition);
Require(Math.Abs(resizedOverlay.Left - resizedVideo.Left) < .01f &&
    Math.Abs(resizedOverlay.Bottom - resizedVideo.Bottom) < .01f, "Custom overlay remains anchored on resize");

var cacheNow = DateTime.UtcNow;
using (var reply = new HttpResponseMessage(System.Net.HttpStatusCode.OK))
{
    Require(MapDiskCache.Expiry(reply, cacheNow, 7) == cacheNow.AddDays(7), "Public tile default lifetime");
    Require(MapDiskCache.Expiry(reply, cacheNow, 30) == cacheNow.AddDays(30), "Provider default lifetime");
    reply.Headers.CacheControl = new() { MaxAge = TimeSpan.FromHours(1) };
    reply.Headers.Age = TimeSpan.FromMinutes(20);
    Require(MapDiskCache.Expiry(reply, cacheNow, 30) == cacheNow.AddMinutes(40), "HTTP max-age and Age");
    reply.Headers.CacheControl.NoStore = true;
    Require(MapDiskCache.Expiry(reply, cacheNow, 30) is null, "Do not persist no-store");
}
string mapCacheProbe = Path.Combine(Path.GetTempPath(), "dji-cache-test-" + Guid.NewGuid().ToString("N"));
try
{
    await MapDiskCache.Write(mapCacheProbe, [1, 2, 3], cacheNow.AddDays(1), CancellationToken.None);
    Require((await MapDiskCache.Read(mapCacheProbe, CancellationToken.None))?.SequenceEqual(new byte[] { 1, 2, 3 }) == true,
        "Valid map cache should be reusable");
    File.SetLastWriteTimeUtc(mapCacheProbe, cacheNow.AddDays(-1));
    Require(await MapDiskCache.Read(mapCacheProbe, CancellationToken.None) is null && File.Exists(mapCacheProbe),
        "Expired map cache should be retained without being treated as fresh");
}
finally { File.Delete(mapCacheProbe); }
Console.WriteLine("Map disk cache freshness, persistence and expiry checks passed.");

sealed class TileFixture : HttpMessageHandler
{
    public string? Request;
    public byte[] Data = [];
    public System.Net.HttpStatusCode Status = System.Net.HttpStatusCode.OK;
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Request = request.RequestUri?.AbsoluteUri;
        return Task.FromResult(new HttpResponseMessage(Status) { Content = new ByteArrayContent(Data) });
    }
}
