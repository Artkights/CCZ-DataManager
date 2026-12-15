using System.Text.Json;
using System.Text.Json.Serialization;
using TerrainMapManager.Models;

namespace TerrainMapManager.Core;

/// <summary>离线草稿 JSON 存取。只存地形格，不含底图数据。</summary>
public sealed class TerrainDraftStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public string GetDraftRoot(string notesRoot, string profileName)
        => Path.Combine(notesRoot, "地形图管理器", Sanitize(profileName));

    public string GetDraftPath(string notesRoot, string profileName, string mapId)
        => Path.Combine(GetDraftRoot(notesRoot, profileName), mapId + ".json");

    public void SaveDraft(string notesRoot, string profileName, TerrainDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var path = GetDraftPath(notesRoot, profileName, draft.MapId);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(draft, JsonOptions));
        File.Move(tmp, path, overwrite: true);
    }

    public TerrainDraft? LoadDraft(string notesRoot, string profileName, string mapId)
    {
        var path = GetDraftPath(notesRoot, profileName, mapId);
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<TerrainDraft>(File.ReadAllText(path), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static string Sanitize(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }
}
