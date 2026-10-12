using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Argus.Web.Services;
using Microsoft.AspNetCore.Http;

namespace Argus.Tests;
public class VectorPmTilesTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ArgusVector-" + Guid.NewGuid().ToString("N"));
    public static byte[] Fixture(string version = "4.15.2", string name = "Protomaps Basemap", string missing = "")
    {
        var layers = new[] { "boundaries", "buildings", "earth", "landcover", "landuse", "places", "pois", "roads", "water" }
            .Where(id => id != missing).Select(id => new { id, fields = new Dictionary<string,string> { ["kind"] = "String" } });
        var metadata = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { name, version, vector_layers = layers, attribution = "<img src=x onerror=alert(1)>" }));
        var original = PmTilesTests.Fixture(1);
        var oldLength = (int)BinaryPrimitives.ReadUInt64LittleEndian(original.AsSpan(32));
        var tile = original.AsSpan(132 + oldLength).ToArray();
        var result = new byte[132 + metadata.Length + tile.Length];
        original.AsSpan(0,132).CopyTo(result);
        void U(int offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(result.AsSpan(offset),value);
        U(32,(ulong)metadata.Length); U(40,(ulong)(132+metadata.Length)); U(56,(ulong)(132+metadata.Length));
        metadata.CopyTo(result,132); tile.CopyTo(result,132+metadata.Length);
        return result;
    }
    private static IFormFile Upload(byte[] bytes) => new FormFile(new MemoryStream(bytes),0,bytes.Length,"PmTilesPackage","regional.pmtiles");
    [Fact] public async Task Protomaps_v4_schema_activates_as_MVT_and_retains_attribution_as_data()
    {
        var store = new PmTilesStore(root);
        var active = await store.ImportAsync(Upload(Fixture()));
        Assert.Equal("MVT",active.TileType);
        Assert.Equal("<img src=x onerror=alert(1)>",active.Attribution);
        Assert.Equal(active,new PmTilesStore(root).Active);
    }
    [Theory] [InlineData("3.0.0","Protomaps Basemap","")] [InlineData("4.0.0","OpenMapTiles","")] [InlineData("4.0.0","Protomaps Basemap","roads")]
    public async Task Unsupported_vector_schema_preserves_previous_archive(string version,string name,string missing)
    {
        var store=new PmTilesStore(root);
        var previous=await store.ImportAsync(Upload(PmTilesTests.Fixture()));
        var error=await Assert.ThrowsAsync<MapTileImportException>(()=>store.ImportAsync(Upload(Fixture(version,name,missing))));
        Assert.Contains("Protomaps",error.Message); Assert.Equal(previous,store.Active);
        Assert.Empty(Directory.GetFiles(root,"*.upload"));
    }
    [Fact] public void Vector_client_uses_only_local_style_renderer_and_upload_size_guard()
    {
        var web=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../Argus.Web"));
        var page=File.ReadAllText(Path.Combine(web,"Pages/Map.cshtml"));
        Assert.Contains("lib/maplibre/maplibre-gl.js",page);
        var js=File.ReadAllText(Path.Combine(web,"wwwroot/js/argus-map.js"));
        Assert.Contains("L.maplibreGL",js); Assert.Contains("/lib/protomaps/style.json",js);
        Assert.Contains("source.tileType === 'MVT'",js);
        var admin=File.ReadAllText(Path.Combine(web,"Pages/Admin/MapTiles.cshtml"));
        Assert.Contains("data-upload-limit",admin);
        Assert.Contains("map-upload.js",admin);
    }
    public void Dispose() { if(Directory.Exists(root)) Directory.Delete(root,true); }
}
