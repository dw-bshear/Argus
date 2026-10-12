using System.Buffers.Binary;
using Argus.Web.Services;
using Microsoft.AspNetCore.Http;

namespace Argus.Tests;
public class PmTilesTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ArgusPmTilesTests-" + Guid.NewGuid().ToString("N"));
    private PmTilesStore Store(long limit = 4096) => new(root, limit);
    // Valid bounded PMTiles v3 fixture: z0, one actual PNG tile, uncompressed root/metadata.
    public static byte[] Fixture(byte type = 2)
    {
        var png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+jRZkAAAAASUVORK5CYII=");
        var metadata = System.Text.Encoding.UTF8.GetBytes("{\"attribution\":\"Test fixture <img src=x onerror=alert(1)>\"}");
        var data = new byte[127 + 5 + metadata.Length + png.Length];
        "PMTiles"u8.CopyTo(data); data[7] = 3;
        void U(int offset, ulong value) => BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(offset), value);
        U(8,127); U(16,5); U(24,132); U(32,(ulong)metadata.Length); U(40,(ulong)(132+metadata.Length)); U(48,0); U(56,(ulong)(132+metadata.Length)); U(64,(ulong)png.Length); U(72,1); U(80,1); U(88,1);
        data[96]=1; data[97]=1; data[98]=1; data[99]=type;
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(102),-1800000000); BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(106),-850000000);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(110),1800000000); BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(114),850000000);
        new byte[]{1,0,1,(byte)png.Length,1}.CopyTo(data,127); metadata.CopyTo(data,132); png.CopyTo(data,132+metadata.Length);
        return data;
    }
    private static IFormFile Upload(byte[] bytes, string name = "world.pmtiles") => new FormFile(new MemoryStream(bytes),0,bytes.Length,"PmTilesPackage",name);
    [Fact] public async Task Raster_upload_activates_immutable_archive_and_survives_new_store()
    {
        var result = await Store().ImportAsync(Upload(Fixture()));
        Assert.Equal("PNG",result.TileType); Assert.Equal(0,result.MinZoom); Assert.Equal(0,result.MaxZoom);
        Assert.Equal(result,Store().Active); Assert.Equal(Fixture(),await File.ReadAllBytesAsync(Store().ArchivePath(result.Id)!));
        Assert.Empty(Directory.GetFiles(root,"*.upload"));
    }
    [Theory] [InlineData(1)] [InlineData(6)] [InlineData(5)] [InlineData(0)]
    public async Task Unsupported_types_do_not_replace_existing_map(byte type)
    {
        var store = Store(); var previous = await store.ImportAsync(Upload(Fixture()));
        var error = await Assert.ThrowsAsync<MapTileImportException>(() => store.ImportAsync(Upload(Fixture(type))));
        Assert.Contains("PNG, JPEG or WebP",error.Message); Assert.Equal(previous,store.Active);
    }
    [Theory] [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    public async Task Invalid_headers_leave_previous_archive_active(int defect)
    {
        var store=Store(); var previous=await store.ImportAsync(Upload(Fixture())); var bad=Fixture();
        if(defect==0) bad[0]=0;
        if(defect==1) bad[7]=4;
        if(defect==2) BinaryPrimitives.WriteUInt64LittleEndian(bad.AsSpan(56),ulong.MaxValue);
        if(defect==3) bad[100]=10;
        if(defect==4) bad[97]=4;
        if(defect==5) bad[132]=(byte)'!';
        await Assert.ThrowsAsync<MapTileImportException>(()=>store.ImportAsync(Upload(bad)));
        Assert.Equal(previous,store.Active); Assert.Single(Directory.GetFiles(root,"*.pmtiles")); Assert.Empty(Directory.GetFiles(root,"*.upload"));
    }
    [Fact] public async Task Size_limit_and_wrong_extension_are_rejected_before_activation()
    {
        await Assert.ThrowsAsync<MapTileImportException>(()=>Store(128).ImportAsync(Upload(Fixture())));
        await Assert.ThrowsAsync<MapTileImportException>(()=>Store().ImportAsync(Upload(Fixture(),"map.zip")));
        Assert.Null(Store().Active);
    }
    [Fact] public async Task Cancelled_upload_keeps_previous_map()
    {
        var store=Store(); var previous=await store.ImportAsync(Upload(Fixture()));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>store.ImportAsync(Upload(Fixture()),new CancellationToken(true)));
        Assert.Equal(previous,store.Active); Assert.Empty(Directory.GetFiles(root,"*.upload"));
    }
    [Fact] public async Task Fallback_selection_preserves_archives_and_rejects_arbitrary_paths()
    {
        var store=Store(); var result=await store.ImportAsync(Upload(Fixture()));
        store.UseRasterZip(); Assert.Null(Store().Active); Assert.NotNull(store.ArchivePath(result.Id));
        Assert.Null(store.ArchivePath("../active")); Assert.Null(store.ArchivePath("missing"));
    }
    [Fact] public void Local_asset_and_admin_upload_contract()
    {
        var web=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../../../Argus.Web"));
        Assert.Contains("lib/pmtiles/pmtiles.js",File.ReadAllText(Path.Combine(web,"Pages/Map.cshtml")));
        var page=File.ReadAllText(Path.Combine(web,"Pages/Admin/MapTiles.cshtml"));
        Assert.Contains("PmTilesPackage",page); Assert.Contains("asp-page-handler=\"PmTiles\"",page);
        var script=File.ReadAllText(Path.Combine(web,"wwwroot/js/argus-map.js")); Assert.Contains("pmtiles.leafletRasterLayer",script); Assert.Contains("/api/map/source",script);
    }
    [Fact] public async Task Unknown_header_counts_are_valid_per_the_official_specification()
    {
        var bytes=Fixture(); bytes.AsSpan(72,24).Clear();
        Assert.Equal("PNG",(await Store().ImportAsync(Upload(bytes))).TileType);
    }
    [Theory] [InlineData(3,"JPEG")] [InlineData(4,"WebP")]
    public async Task Supported_raster_type_headers_are_accepted(byte type,string expected)
    {
        Assert.Equal(expected,(await Store().ImportAsync(Upload(Fixture(type)))).TileType);
    }
    [Fact] public async Task Concurrent_imports_keep_immutable_versions_and_publish_a_complete_manifest()
    {
        var store=Store(); var first=Fixture(); var second=Fixture(); second[118]=1;
        var results=await Task.WhenAll(store.ImportAsync(Upload(first)),store.ImportAsync(Upload(second)));
        Assert.Contains(Store().Active,results); Assert.Equal(2,Directory.GetFiles(root,"*.pmtiles").Length);
        Assert.All(results,r=>Assert.NotNull(store.ArchivePath(r.Id)));
    }
    [Fact] public async Task New_admin_handlers_deny_before_dependencies()
    {
        foreach(var role in new string?[]{null,"View","User"})
        {
            var principal=role is null ? new System.Security.Claims.ClaimsPrincipal() : new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(new[]{new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.Role,role)},"Test"));
            var page=new Argus.Web.Pages.Admin.MapTilesModel(null!,null!) { PageContext=new Microsoft.AspNetCore.Mvc.RazorPages.PageContext { HttpContext=new DefaultHttpContext{User=principal} } };
            Assert.IsType<Microsoft.AspNetCore.Mvc.ForbidResult>(await page.OnPostPmTilesAsync(CancellationToken.None));
            Assert.IsType<Microsoft.AspNetCore.Mvc.ForbidResult>(page.OnPostRasterZip());
        }
    }
    [Fact] public async Task Gzip_directory_and_metadata_are_supported_with_bounded_decoding()
    {
        static byte[] Gzip(byte[] input) { using var output=new MemoryStream(); using(var gzip=new System.IO.Compression.GZipStream(output,System.IO.Compression.CompressionLevel.SmallestSize,true)) gzip.Write(input); return output.ToArray(); }
        var original=Fixture(); var metadataLength=(int)BinaryPrimitives.ReadUInt64LittleEndian(original.AsSpan(32));
        byte[] Repack(byte[] metadata)
        {
            var rootBytes=Gzip(original.AsSpan(127,5).ToArray()); var meta=Gzip(metadata); var png=original.AsSpan(132+metadataLength).ToArray();
            var bytes=new byte[127+rootBytes.Length+meta.Length+png.Length]; original.AsSpan(0,127).CopyTo(bytes);
            void U(int offset,ulong value)=>BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(offset),value);
            U(16,(ulong)rootBytes.Length); U(24,(ulong)(127+rootBytes.Length)); U(32,(ulong)meta.Length);
            U(40,(ulong)(127+rootBytes.Length+meta.Length)); U(56,(ulong)(127+rootBytes.Length+meta.Length));
            bytes[97]=2;rootBytes.CopyTo(bytes,127);meta.CopyTo(bytes,127+rootBytes.Length);png.CopyTo(bytes,127+rootBytes.Length+meta.Length);return bytes;
        }
        var store=Store(); var valid=await store.ImportAsync(Upload(Repack(original.AsSpan(132,metadataLength).ToArray())));
        var error=await Assert.ThrowsAsync<MapTileImportException>(()=>store.ImportAsync(Upload(Repack(new byte[1024*1024+1]))));
        Assert.Contains("validation limit",error.Message);Assert.Equal(valid,store.Active);
    }
    [Fact] public async Task Actual_stream_size_is_bounded_even_if_the_reported_length_is_false()
    {
        var bytes=Fixture(); var liar=new MisreportedFile(bytes,128);
        await Assert.ThrowsAsync<MapTileImportException>(()=>Store(128).ImportAsync(liar));
        Assert.Null(Store().Active);Assert.Empty(Directory.GetFiles(root,"*.upload"));
    }
    private sealed class MisreportedFile(byte[] bytes,long reported) : IFormFile
    {
        public string ContentType=>"application/octet-stream"; public string ContentDisposition=>""; public IHeaderDictionary Headers {get;set;}=new HeaderDictionary();
        public long Length=>reported;public string Name=>"PmTilesPackage";public string FileName=>"../../map.pmtiles";
        public Stream OpenReadStream()=>new MemoryStream(bytes);
        public void CopyTo(Stream target)=>target.Write(bytes);
        public Task CopyToAsync(Stream target,CancellationToken token=default)=>target.WriteAsync(bytes,token).AsTask();
    }
    public void Dispose() { if(Directory.Exists(root)) Directory.Delete(root,true); }
}
