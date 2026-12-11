using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

namespace DjiMinimap;

// Owned by the preview UI. Only the visible window queues network work.
internal sealed class OsmLiveTiles(MapView view, Func<int, int, CancellationToken, Task<Bitmap>> read) : IDisposable
{
    private const int MemoryTiles = 80;
    private readonly CancellationTokenSource cancellation = new();
    private readonly Dictionary<Point, (Bitmap Image, long Seen)> tiles = new();
    private readonly Dictionary<Point, DateTime> failures = new();
    private Point[] wanted = [];
    private Rectangle window;
    private MapPatch? mosaic;
    private bool dirty, pumping, disposed;
    private long generation;
    public event Action? Changed;
    public int Total => wanted.Length;
    public int Complete => wanted.Count(tiles.ContainsKey);
    public int Failed => wanted.Count(cell => failures.TryGetValue(cell, out var retryAt) && retryAt > DateTime.UtcNow);
    public bool Ready => Total > 0 && Complete == Total;

    public MapPatch? Frame(RectangleF visible)
    {
        var range = LiveTileWindow.Cells(view, visible);
        if (range != window)
        {
            window = range;
            var cells = new List<Point>();
            for (int y = range.Top; y < range.Bottom; y++)
                for (int x = range.Left; x < range.Right; x++)
                    cells.Add(new(x, y));
            double cx = range.Left + (range.Width - 1) / 2d, cy = range.Top + (range.Height - 1) / 2d;
            wanted = cells.OrderBy(p => Math.Abs(p.X - cx) + Math.Abs(p.Y - cy)).ToArray();
            generation++;
            foreach (var cell in wanted)
                if (tiles.TryGetValue(cell, out var entry)) tiles[cell] = (entry.Image, generation);
            dirty = true;
            Changed?.Invoke();
        }

        if (!pumping && wanted.Any(CanRead)) _ = Pump();
        return Compose();
    }

    public MapPatch? Snapshot()
    {
        if (!Ready || Compose() is not { } patch) return null;
        return patch with { Image = new Bitmap(patch.Image) };
    }

    public OsmTileSnapshot CaptureLoadedTiles() => new(tiles.GroupBy(pair => new Point(LiveTileWindow.WrapColumn(pair.Key.X, view.Zoom), pair.Key.Y))
        .ToDictionary(group => group.Key, group => new Bitmap(group.First().Value.Image)));

    private bool CanRead(Point cell) => !tiles.ContainsKey(cell) &&
        (!failures.TryGetValue(cell, out var retryAt) || retryAt <= DateTime.UtcNow);

    private async Task Pump()
    {
        pumping = true;
        try
        {
            // Return to the message loop before requesting tiles from a paint event.
            await Task.Yield();
            while (!disposed)
            {
                int index = Array.FindIndex(wanted, CanRead);
                if (index < 0) break;
                Point cell = wanted[index];
                try
                {
                    var image = await read(LiveTileWindow.WrapColumn(cell.X, view.Zoom), cell.Y, cancellation.Token);
                    if (disposed) { image.Dispose(); return; }
                    if (image.Width != 256 || image.Height != 256)
                    {
                        image.Dispose();
                        throw new InvalidDataException("公共瓦片尺寸异常。");
                    }
                    failures.Remove(cell);
                    tiles.Add(cell, (image, generation));
                    if (tiles.Count > MemoryTiles)
                    {
                        var oldest = tiles.Where(item => !window.Contains(item.Key)).DefaultIfEmpty().MinBy(item => item.Value.Seen);
                        if (oldest.Value.Image is { } discarded)
                        {
                            tiles.Remove(oldest.Key);
                            discarded.Dispose();
                        }
                    }
                    dirty = true;
                }
                catch (OperationCanceledException) when (disposed) { return; }
                catch (Exception ex) when (ex is HttpRequestException or IOException or ArgumentException or InvalidDataException
                    or OperationCanceledException or System.Runtime.InteropServices.ExternalException)
                {
                    failures[cell] = DateTime.UtcNow.AddSeconds(20);
                    if (failures.Count > MemoryTiles)
                        failures.Remove(failures.MinBy(item => item.Value).Key);
                }
                Changed?.Invoke();
            }
        }
        finally
        {
            pumping = false;
            if (disposed) cancellation.Dispose();
        }
    }

    private MapPatch? Compose()
    {
        if (!dirty) return mosaic;
        dirty = false;
        mosaic?.Image.Dispose();
        mosaic = null;
        if (window.Width <= 0 || window.Height <= 0 || Complete == 0) return null;

        var bitmap = new Bitmap(window.Width * 256, window.Height * 256, PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.CompositingMode = CompositingMode.SourceCopy;
            foreach (var cell in wanted)
                if (tiles.TryGetValue(cell, out var entry))
                    graphics.DrawImageUnscaled(entry.Image, (cell.X - window.Left) * 256, (cell.Y - window.Top) * 256);
        }

        double scale = view.RasterScale;
        mosaic = new(bitmap, new RectangleF(
            (float)((window.Left * 256 - view.X * view.Scale) * scale + 256),
            (float)((window.Top * 256 - view.Y * view.Scale) * scale + 256),
            (float)(bitmap.Width * scale), (float)(bitmap.Height * scale)));
        return mosaic;
    }

    public void Dispose()
    {
        disposed = true;
        Changed = null;
        cancellation.Cancel();
        if (!pumping) cancellation.Dispose();
        mosaic?.Image.Dispose();
        foreach (var entry in tiles.Values) entry.Image.Dispose();
        tiles.Clear();
    }
}


internal sealed class OsmTileSnapshot(Dictionary<Point, Bitmap> tiles) : IDisposable
{
    public Bitmap? Get(Point cell) => tiles.GetValueOrDefault(cell);

    public void Dispose()
    {
        foreach (var tile in tiles.Values) tile.Dispose();
    }
}
