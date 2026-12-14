namespace DjiMinimap;

internal static class MapCredit
{
    // A grid has no provider. The preview explicitly opts into a labelled example.
    internal static string Text(MapSource actual, MapSource? sample = null)
    {
        if (actual == MapSource.Grid && sample is null) return "";
        var provider = actual == MapSource.Grid ? sample : actual;
        string credit = provider switch
        {
            MapSource.Osm => "© OpenStreetMap contributors",
            MapSource.Amap => "© 高德地图",
            MapSource.Tianditu => "© 天地图",
            _ => "地图版权署名"
        };
        return actual == MapSource.Grid ? $"示例 · {credit}" : credit;
    }
}
