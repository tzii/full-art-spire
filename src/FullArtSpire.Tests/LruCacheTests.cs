namespace FullArtSpire.Tests;

internal static class LruCacheTests
{
    private sealed class Resource : IDisposable
    {
        internal bool Disposed;
        public void Dispose() => Disposed=true;
    }
    private static void CheckDds()
    {
        // A 4x6 base level occupies two blocks, followed by 2x3 and 1x1.
        foreach (var (format, code, block) in new[] {
            (Godot.Image.Format.Dxt1, "DXT1", 8), (Godot.Image.Format.Dxt5, "DXT5", 16),
            (Godot.Image.Format.BptcRgba, "DX10", 16) })
        {
            byte[] data = new byte[(code == "DX10" ? 148 : 128) + 4 * block];
            void Put(int offset, int number) =>
                System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(offset), number);
            "DDS "u8.CopyTo(data);
            Put(4, 124); Put(8, 0xa1007); Put(12, 6); Put(16, 4); Put(20, 2 * block);
            Put(28, 3); Put(76, 32); Put(80, 4); Put(108, 0x401008);
            System.Text.Encoding.ASCII.GetBytes(code).CopyTo(data, 84);
            if (code == "DX10") { Put(128, 98); Put(132, 3); Put(140, 1); }
            bool Valid(byte[] bytes) => GpuTextureVariants.HasCompletePayload(bytes, 4, 6, format);
            if (!Valid(data) || Valid(data[..^1]) || Valid(data[..127]))
                throw new InvalidOperationException($"Failed DDS length check for {code}");
            Put(20, 0);
            if (Valid(data)) throw new InvalidOperationException($"Invalid linear size accepted for {code}");
            Put(20, 2 * block); Put(8, 0x21007);
            if (Valid(data)) throw new InvalidOperationException($"Missing linear size flag accepted for {code}");
        }
    }

    internal static void Run()
    {
        static void Require(bool condition,string detail) { if(!condition)throw new InvalidOperationException(detail); }
        long clock = 0;
        var checks = new RetryCache<string, LayerVerdict>(3, verdict => verdict == LayerVerdict.ReadFailure,
            now: () => clock);
        checks.Set("invalid", LayerVerdict.Rejected);
        Require(checks.Set("locked", LayerVerdict.ReadFailure), "First load failure was silent");
        clock += 2000;
        Require(!checks.TryGetValue("locked", out _), "Transient failure did not expire");
        Require(!checks.Set("locked", LayerVerdict.ReadFailure), "Repeated failure warned twice");
        clock += 60000;
        Require(checks.TryGetValue("invalid", out var result) && result == LayerVerdict.Rejected,
            "Rejected pixels triggered another scan");
        Require(!checks.TryGetValue("invalid-new-write-time", out _), "New file inherited rejection");
        checks.Set("locked", LayerVerdict.Accepted);
        Require(!checks.Set("locked", LayerVerdict.ReadFailure), "Late failure hid a pass");
        checks.Clear();
        Require(checks.Set("locked", LayerVerdict.ReadFailure), "Reload did not reset warnings");
        CheckDds();
        foreach (string extension in new[] { ".png", ".dds" })
        foreach (bool background in new[] { false, true })
        {
            long now = 100;
            var textures = new RetryCache<string, Resource?>(2, value => value is null,
                StringComparer.OrdinalIgnoreCase, () => now);
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + extension);
            var loader = new BackgroundLoader<string, Resource>(1, startThreads: false);
            Resource Read()
            {
                _ = File.ReadAllBytes(path);
                return new Resource();
            }
            void Load()
            {
                if (textures.TryGetValue(path, out _)) return;
                if (background)
                {
                    loader.Request(path, Read, (value, _) => textures.Set(path, value));
                    Require(loader.RunOne(), "Background read was skipped");
                    loader.Drain();
                }
                else
                {
                    try { textures.Set(path, Read()); }
                    catch (FileNotFoundException) { textures.Set(path, null); }
                }
            }
            try
            {
                Load();
                now += 1999;
                File.WriteAllBytes(path, new byte[] { 1 });
                Load();
                Require(textures.TryGetValue(path, out var failed) && failed is null, "Missing entry not throttled");
                textures.Set(path, null);
                now++;
                Require(!textures.TryGetValue(path, out _), "Retry deadline moved on a read");
                Load();
                Require(textures.TryGetValue(path, out var restored) && restored is not null, "Restored file unavailable");
                textures.Set(path, null);
                now += 3000;
                Require(textures.TryGetValue(path.ToUpperInvariant(), out var current)
                    && ReferenceEquals(restored, current), "Late failure hid restored art");
                textures.Clear();
                textures.Set(path, null);
                textures.Set(path, restored);
                Require(textures.TryGetValue(path, out current) && ReferenceEquals(restored, current),
                    "Concurrent success could not replace an unexpired failure");
            }
            finally { File.Delete(path); }
        }
        var cache=new LruCache<string,Resource?>(2,StringComparer.OrdinalIgnoreCase);
        var first=new Resource();var second=new Resource();var third=new Resource();
        cache.Set("first",first);cache.Set("second",second);
        Require(cache.TryGetValue("FIRST",out var loaded)&&ReferenceEquals(first,loaded),"LRU preserves path comparer and identity");
        Require(cache.ContainsKey("second"),"membership check finds an entry");
        cache.Set("third",third);
        Require(cache.Count==2&&!cache.TryGetValue("second",out _),"LRU evicts least recently read entry; membership does not promote");
        Require(!second.Disposed,"Eviction must not dispose a potentially live resource");
        cache.Set("missing",null);
        Require(cache.TryGetValue("missing",out var missing)&&missing is null,"Negative entries are cached and bounded");
        cache.Set("missing",third);
        Require(cache.Count==2&&cache.TryGetValue("missing",out var recovered)&&ReferenceEquals(third,recovered),"Replacement updates existing key");
        cache.Clear();
        Require(cache.Count==0&&!cache.TryGetValue("missing",out _)&&!first.Disposed&&!third.Disposed,"Invalidation drops ownership without disposal");
        bool rejected=false;try { _=new LruCache<int,int>(0); }catch(ArgumentOutOfRangeException) {rejected=true;}
        Require(rejected,"LRU requires a positive limit");
        var turnover=new LruCache<int,int>(48);
        for(int i=0;i<577;i++)turnover.Set(i,i);
        Require(turnover.Count==48&&!turnover.TryGetValue(528,out _)&&turnover.TryGetValue(529,out _),"577-card turnover remains bounded");
        Console.WriteLine("Bounded LRU ownership, recency, negative-cache and 577-entry turnover tests passed");
    }
}
