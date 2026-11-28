using System.Security.Cryptography;
using System.Text.Json;

namespace RangeManager.App;

public sealed record RangeSnapshotInfo(
    string Id,
    DateTime CreatedUtc,
    string VersionText,
    string ExeSha256,
    int BindingCount,
    string StatePath,
    string BlockPath);

/// <summary>
/// Successful-save snapshots of the managed range block. They live in a
/// sidecar folder so a later external overwrite of the executable can be
/// repaired exactly, even when no transaction backup survives.
/// </summary>
public static class RangeRuntimeSnapshotStore
{
    public const int Keep = 5;
    private const string ManifestName = "manifest.json";

    internal sealed class Manifest
    {
        public List<ManifestEntry> Entries { get; set; } = [];
    }

    internal sealed class ManifestEntry
    {
        public string Id { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public EngineVersion Version { get; set; }
        public string ExeSha256 { get; set; } = "";
        public int BindingCount { get; set; }
        public string StateFile { get; set; } = "";
        public string BlockFile { get; set; } = "";
    }

    public static string DirectoryFor(string root) =>
        Path.Combine(Path.GetFullPath(root), ".ccz-range-recovery");

    public static bool TrySave(string root, byte[] candidateExe, ManagedRangeRuntime.RuntimeState state)
    {
        try
        {
            string directory = DirectoryFor(root);
            Directory.CreateDirectory(directory);
            string id = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            string statePath = Path.Combine(directory, id + ".state.json");
            File.WriteAllBytes(statePath,
                JsonSerializer.SerializeToUtf8Bytes(state, new JsonSerializerOptions { WriteIndented = true }));

            string blockPath = Path.Combine(directory, id + ".block.bin");
            try
            {
                var exe = new PeFile(Path.Combine(root, "Ekd5.exe"), candidateExe);
                if (ManagedRangeRuntime.TryGetBlockRegion(exe, out int start, out int end))
                    File.WriteAllBytes(blockPath, candidateExe.AsSpan(start, end - start).ToArray());
            }
            catch
            {
            }

            var manifest = LoadManifest(directory);
            manifest.Entries.Insert(0, new ManifestEntry
            {
                Id = id,
                CreatedUtc = DateTime.UtcNow,
                Version = state.Version,
                ExeSha256 = Convert.ToHexString(SHA256.HashData(candidateExe)),
                BindingCount = state.Bindings.Count,
                StateFile = Path.GetFileName(statePath),
                BlockFile = File.Exists(blockPath) ? Path.GetFileName(blockPath) : ""
            });
            while (manifest.Entries.Count > Keep)
            {
                var last = manifest.Entries[^1];
                manifest.Entries.RemoveAt(manifest.Entries.Count - 1);
                TryDelete(directory, last);
            }
            SaveManifest(directory, manifest);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static IReadOnlyList<RangeSnapshotInfo> Enumerate(string root)
    {
        string directory = DirectoryFor(root);
        var manifest = LoadManifest(directory);
        var result = new List<RangeSnapshotInfo>();
        foreach (var entry in manifest.Entries)
        {
            string statePath = Path.Combine(directory, entry.StateFile);
            if (!File.Exists(statePath)) continue;
            string blockPath = Path.Combine(directory, entry.BlockFile);
            result.Add(new RangeSnapshotInfo(entry.Id, entry.CreatedUtc,
                RangeRuntimeHealth.VersionText(entry.Version), entry.ExeSha256,
                entry.BindingCount, statePath, File.Exists(blockPath) ? blockPath : ""));
        }
        return result;
    }

    public static ManagedRangeRuntime.RuntimeState? TryLoad(RangeSnapshotInfo snapshot)
        => RangeRepairService.LoadState(snapshot.StatePath, out _);

    private static Manifest LoadManifest(string directory)
    {
        try
        {
            string path = Path.Combine(directory, ManifestName);
            if (!File.Exists(path)) return new Manifest();
            return JsonSerializer.Deserialize<Manifest>(File.ReadAllBytes(path)) ?? new Manifest();
        }
        catch
        {
            return new Manifest();
        }
    }

    private static void SaveManifest(string directory, Manifest manifest) =>
        File.WriteAllBytes(Path.Combine(directory, ManifestName),
            JsonSerializer.SerializeToUtf8Bytes(manifest, new JsonSerializerOptions { WriteIndented = true }));

    private static void TryDelete(string directory, ManifestEntry entry)
    {
        foreach (string name in new[] { entry.StateFile, entry.BlockFile })
        {
            if (name.Length == 0) continue;
            try { File.Delete(Path.Combine(directory, name)); } catch { }
        }
    }
}
