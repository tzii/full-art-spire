namespace FullArtSpire.Tests;

internal static class LayerVerdictStoreTests
{
    internal static void Run()
    {
        static void Require(bool condition, string detail) { if (!condition) throw new InvalidOperationException(detail); }

        string folder = Path.Combine(Path.GetTempPath(), "full-art-spire-verdicts-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "nested", LayerVerdictStore.FileName);
        try
        {
            var store = new LayerVerdictStore(path);
            Require(store.Count == 0 && !store.Dirty, "a missing file starts empty");
            Require(!store.HasPassed("gpu|card a"), "nothing has passed yet");
            store.RememberPass("gpu|card a");
            store.RememberPass("gpu|card a");
            Require(store.Count == 1 && store.Dirty, "a pass is remembered once");
            store.Save();
            Require(!store.Dirty && File.Exists(path) && !File.Exists(path + ".tmp"), "save creates the folder and replaces the file");
            Require(!File.ReadAllText(path).Contains("card a"), "the file holds hashes, not paths");

            var reloaded = new LayerVerdictStore(path);
            Require(reloaded.HasPassed("gpu|card a") && !reloaded.HasPassed("png|card a") && !reloaded.HasPassed("gpu|card b"),
                "a later session knows exactly the passed key");
            reloaded.RememberPass("gpu|card b");
            reloaded.Save();
            Require(new LayerVerdictStore(path).Count == 2, "new passes are added to the saved ones");

            File.WriteAllText(path, "{\"rules\":" + (LayerVerdictStore.RulesVersion + 1) + ",\"passed\":[\""
                + LayerVerdictStore.Hash("gpu|card a") + "\"]}");
            Require(new LayerVerdictStore(path).Count == 0, "passes under other admission rules are checked again");
            File.WriteAllText(path, "{\"rules\":" + LayerVerdictStore.RulesVersion + ",\"passed\":[\"not a hash\", 3, \""
                + LayerVerdictStore.Hash("gpu|card a") + "\"]}");
            Require(new LayerVerdictStore(path).Count == 1, "entries that are not hashes are ignored");
            File.WriteAllText(path, "{ broken");
            Require(new LayerVerdictStore(path).Count == 0, "a corrupt file starts empty");
            File.WriteAllText(path, "[]");
            Require(new LayerVerdictStore(path).Count == 0, "a file of another shape starts empty");

            var full = new LayerVerdictStore(Path.Combine(folder, "full.json"));
            for (int i = 0; i <= LayerVerdictStore.MaxEntries; i++) full.RememberPass("card " + i);
            Require(full.Count == LayerVerdictStore.MaxEntries && !full.HasPassed("card 0")
                    && full.HasPassed("card " + LayerVerdictStore.MaxEntries),
                "past the limit the oldest passes are dropped");
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        Console.WriteLine("Layer check store tests passed");
    }
}
