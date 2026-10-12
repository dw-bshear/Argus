using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Argus.Web.Services;

/// <summary>Single-writer, immutable archives and an atomically replaced active manifest.
/// Storage is a service-owned directory, never a user-supplied path or web root.</summary>
public sealed class PmTilesStore(string root, long maximumBytes = 512L * 1024 * 1024)
{
    public const long HardMaximumBytes = 8L * 1024 * 1024 * 1024;
    private const int SectionLimit = 1024 * 1024;
    private readonly SemaphoreSlim writer = new(1, 1);
    public long MaximumBytes { get; } = maximumBytes is >= 127 and <= HardMaximumBytes ? maximumBytes : throw new ArgumentOutOfRangeException(nameof(maximumBytes));
    private string Manifest => Path.Combine(root, "active.json");
    public PmTilesArchive? Active
    {
        get
        {
            if (!File.Exists(Manifest)) return null;
            try
            {
                var result = JsonSerializer.Deserialize<PmTilesArchive>(File.ReadAllText(Manifest));
                return result is not null && ArchivePath(result.Id) is not null ? result : null;
            }
            catch (JsonException) { return null; }
        }
    }
    public string? ArchivePath(string id) => id.Length == 64 && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f') && File.Exists(Path.Combine(root, id + ".pmtiles")) ? Path.Combine(root, id + ".pmtiles") : null;

    public async Task<PmTilesArchive> ImportAsync(IFormFile file, CancellationToken cancellationToken = default)
    {
        if (!Path.GetExtension(file.FileName).Equals(".pmtiles", StringComparison.OrdinalIgnoreCase)) throw Invalid("Choose a .pmtiles archive.");
        if (file.Length < 127 || file.Length > MaximumBytes) throw Invalid($"Archive must be between 127 and {MaximumBytes:N0} bytes.");
        await writer.WaitAsync(cancellationToken);
        var staging = Path.Combine(root, Guid.NewGuid().ToString("N") + ".upload");
        var manifestStaging = staging + ".json";
        try
        {
            Directory.CreateDirectory(root);
            string id;
            await using (var source = file.OpenReadStream())
            await using (var destination = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
            using (var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256))
            {
                var buffer = new byte[65536]; long total = 0; int count;
                while ((count = await source.ReadAsync(buffer, cancellationToken)) != 0)
                {
                    total += count;
                    if (total > MaximumBytes) throw Invalid("Archive exceeds the configured upload limit.");
                    hash.AppendData(buffer, 0, count);
                    await destination.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                }
                if (total != file.Length) throw Invalid("Archive upload was incomplete.");
                await destination.FlushAsync(cancellationToken);
                destination.Flush(flushToDisk: true);
                id = Convert.ToHexStringLower(hash.GetHashAndReset());
            }
            var archive = await ValidateAsync(staging, id, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var target = Path.Combine(root, id + ".pmtiles");
            if (!File.Exists(target)) File.Move(staging, target);
            await File.WriteAllTextAsync(manifestStaging, JsonSerializer.Serialize(archive), cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(manifestStaging, Manifest, overwrite: true);
            return archive;
        }
        catch (Exception error) when (error is InvalidDataException or JsonException or OverflowException or EndOfStreamException)
        { throw Invalid("Archive contains invalid PMTiles structure or metadata.", error); }
        finally
        {
            File.Delete(staging); File.Delete(manifestStaging); writer.Release();
        }
    }
    public void UseRasterZip()
    {
        writer.Wait();
        try { File.Delete(Manifest); }
        finally { writer.Release(); }
    }
    private static async Task<PmTilesArchive> ValidateAsync(string path, string id, CancellationToken cancellationToken)
    {
        await using var stream = File.OpenRead(path);
        var h = new byte[127]; await stream.ReadExactlyAsync(h, cancellationToken);
        if (!h.AsSpan(0,7).SequenceEqual("PMTiles"u8) || h[7] != 3) throw Invalid("Only valid PMTiles version 3 archives are supported.");
        if (h[99] is not (1 or 2 or 3 or 4)) throw Invalid("Only Protomaps v4 MVT or raster PNG, JPEG or WebP PMTiles are supported.");
        if (h[97] is not (1 or 2) || h[98] is not (1 or 2)) throw Invalid("Only uncompressed or gzip PMTiles compression is supported.");
        if (h[100] > h[101] || h[101] > 26 || h[118] > 26 || h[96] > 1) throw Invalid("Archive contains invalid zoom levels or flags.");
        ulong U(int offset) => BinaryPrimitives.ReadUInt64LittleEndian(h.AsSpan(offset));
        double P(int offset) => BinaryPrimitives.ReadInt32LittleEndian(h.AsSpan(offset)) / 10000000d;
        var sections = new[] {(U(8),U(16)),(U(24),U(32)),(U(40),U(48)),(U(56),U(64))};
        foreach (var (offset,length) in sections)
            if (offset < 127 || offset > (ulong)stream.Length || length > (ulong)stream.Length - offset) throw Invalid("Archive section is outside the file.");
        var occupied = sections.Where(s => s.Item2 > 0).OrderBy(s => s.Item1).ToArray();
        for (var i=1;i<occupied.Length;i++) if (occupied[i].Item1 < occupied[i-1].Item1 + occupied[i-1].Item2) throw Invalid("Archive sections overlap.");
        if (U(16) == 0 || U(8) + U(16) > 16384 || U(32) is 0 or > SectionLimit || U(64) == 0 || (U(88) != 0 && U(80) != 0 && U(88) > U(80)) || (U(80) != 0 && U(72) != 0 && U(80) > U(72))) throw Invalid("Archive has invalid directory, metadata or tile counts.");
        var west=P(102); var south=P(106); var east=P(110); var north=P(114);
        if (west < -180 || east > 180 || south < -90 || north > 90 || west >= east || south >= north || P(119) is < -180 or > 180 || P(123) is < -90 or > 90) throw Invalid("Archive has invalid geographic bounds.");
        async Task<byte[]> Section(ulong offset, ulong length)
        {
            stream.Position = (long)offset; var bytes = new byte[(int)length]; await stream.ReadExactlyAsync(bytes,cancellationToken);
            if (h[97] == 1) return bytes;
            using var gzip = new GZipStream(new MemoryStream(bytes),CompressionMode.Decompress);
            using var decoded = new MemoryStream(); var buffer=new byte[8192]; int count;
            while ((count=await gzip.ReadAsync(buffer,cancellationToken)) != 0)
            { if (decoded.Length + count > SectionLimit) throw Invalid("Archive metadata or directory exceeds the validation limit."); await decoded.WriteAsync(buffer.AsMemory(0,count),cancellationToken); }
            return decoded.ToArray();
        }
        var directory = await Section(U(8),U(16));
        ValidateRoot(directory,U(48),U(64));
        using var metadata = JsonDocument.Parse(await Section(U(24),U(32)),new JsonDocumentOptions { MaxDepth=32 });
        if (metadata.RootElement.ValueKind != JsonValueKind.Object) throw Invalid("Archive metadata must be a JSON object.");
        var attribution = metadata.RootElement.TryGetProperty("attribution",out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() ?? "" : "Offline map tiles";
        if (attribution.Length > 4096) throw Invalid("Archive attribution exceeds the validation limit.");
        if (h[99] == 1) ValidateVectorSchema(metadata.RootElement);
        return new(id, h[99] switch { 1 => "MVT", 2 => "PNG", 3 => "JPEG", _ => "WebP" },h[100],h[101],west,south,east,north,attribution,stream.Length);
    }
    private static void ValidateVectorSchema(JsonElement metadata)
    {
        const string message = "Vector archives must use the Protomaps Basemap v4 schema with its nine standard layers. OpenMapTiles and arbitrary MVT are not supported (raster PNG, JPEG or WebP remains available).";
        if (!metadata.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String || name.GetString() != "Protomaps Basemap" ||
            !metadata.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.String ||
            !Version.TryParse(version.GetString(), out var parsed) || parsed.Major != 4 ||
            !metadata.TryGetProperty("vector_layers", out var layers) || layers.ValueKind != JsonValueKind.Array || layers.GetArrayLength() != 9)
            throw Invalid(message);
        var required = new HashSet<string>(["boundaries", "buildings", "earth", "landcover", "landuse", "places", "pois", "roads", "water"], StringComparer.Ordinal);
        foreach (var layer in layers.EnumerateArray())
        {
            if (layer.ValueKind != JsonValueKind.Object || !layer.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String || !required.Remove(id.GetString()!) ||
                !layer.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Object ||
                !fields.TryGetProperty("kind", out var kind) || kind.ValueKind != JsonValueKind.String || kind.GetString() != "String")
                throw Invalid(message);
        }
        if (required.Count != 0) throw Invalid(message);
    }
    private static void ValidateRoot(byte[] bytes, ulong leavesLength, ulong tilesLength)
    {
        int position=0;
        ulong V()
        {
            ulong value=0;
            for(var shift=0;shift<64;shift+=7)
            {
                if(position>=bytes.Length) throw Invalid("Archive directory is truncated.");
                var b=bytes[position++]; if(shift==63 && b>1) throw Invalid("Archive directory integer overflows.");
                value|=(ulong)(b&127)<<shift; if((b&128)==0) return value;
            }
            throw Invalid("Archive directory integer overflows.");
        }
        var count=V(); if(count is 0 or > 65536) throw Invalid("Archive root directory exceeds the validation limit.");
        ulong tileId=0;
        for(ulong i=0;i<count;i++) { var delta=V(); if(i>0 && delta==0) throw Invalid("Archive directory tile IDs are not ordered."); tileId=checked(tileId+delta); if(tileId>9007199254740991) throw Invalid("Archive tile ID exceeds browser integer precision."); }
        var runs=new ulong[(int)count]; var lengths=new ulong[(int)count];
        for(var i=0;i<runs.Length;i++) runs[i]=V();
        for(var i=0;i<lengths.Length;i++) { lengths[i]=V(); if(lengths[i]==0) throw Invalid("Archive directory has empty entries."); }
        ulong next=0;
        for(var i=0;i<runs.Length;i++)
        {
            var encoded=V(); if(i==0 && encoded==0) throw Invalid("Archive directory has an invalid first offset.");
            var offset=encoded==0 ? next : encoded-1; var available=runs[i]==0 ? leavesLength : tilesLength;
            if(offset>available || lengths[i]>available-offset) throw Invalid("Archive directory entry is outside its section.");
            next=checked(offset+lengths[i]);
        }
        if(position!=bytes.Length) throw Invalid("Archive directory has trailing bytes.");
    }
    private static MapTileImportException Invalid(string message, Exception? inner=null) => inner is null ? new(message) : new(message,inner);
}
public sealed record PmTilesArchive(string Id, string TileType, int MinZoom, int MaxZoom, double West, double South, double East, double North, string Attribution, long Length);
