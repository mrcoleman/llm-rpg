using System.Text.Json;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Save;

// Default root: $XDG_DATA_HOME/llm-rpg, else $HOME/.local/share/llm-rpg
// (Windows: %LOCALAPPDATA%\llm-rpg). Writes are atomic (same-dir .tmp +
// File.Move overwrite; a failed write deletes its .tmp before rethrowing).
// Readers throw FileNotFoundException on a missing file, except ReadDialog
// (null = fresh NPC). Ids must be non-empty with no path separators —
// a traversal safety net for internally-generated ids.

/// <summary>
/// One row of <see cref="SaveRepository.ListCampaigns"/> — a projection of
/// campaign.json + party.json, never persisted itself. PartyAvgLevel is the
/// floored average level of the ACTIVE party only; 0 when party.json is
/// missing or corrupt.
/// </summary>
public record CampaignInfo(
    string Id,
    string Name,
    int Day,
    string Status,
    string CastleVariant,
    int PartyAvgLevel);

/// <summary>
/// All file IO of the campaign save under <c>&lt;root&gt;/campaigns/</c>,
/// written atomically (dungeons via <see cref="DungeonFileIo"/>). A null/blank
/// constructor root is resolved by default; when no root can be resolved the
/// constructor throws <see cref="InvalidOperationException"/>.
/// </summary>
public sealed class SaveRepository(string? root = null)
{
    /// <summary>The resolved root directory; all paths are relative to it.</summary>
    public string Root { get; } = string.IsNullOrWhiteSpace(root) ? ResolveDefaultRoot() : root;

    // Null members emit as JSON null here (unlike DungeonFileIo, which omits them).
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    /// <summary>Creates <c>&lt;root&gt;/campaigns/&lt;campaignId&gt;/</c> (idempotent).</summary>
    public void EnsureCampaignDir(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        Directory.CreateDirectory(Path.Combine(Root, "campaigns"));
        Directory.CreateDirectory(CampaignDir(campaignId));
    }

    /// <summary>Atomically writes <c>campaigns/&lt;campaignId&gt;/campaign.json</c>.</summary>
    public void WriteCampaignMeta(string campaignId, CampaignMeta meta)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(meta);
        WriteJson(CampaignFile(campaignId, "campaign.json"), meta);
    }

    /// <summary>Atomically writes <c>campaigns/&lt;campaignId&gt;/party.json</c>.</summary>
    public void WriteParty(string campaignId, PartyFile party)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(party);
        WriteJson(CampaignFile(campaignId, "party.json"), party);
    }

    /// <summary>Atomically writes <c>campaigns/&lt;campaignId&gt;/inventory.json</c>.</summary>
    public void WriteInventory(string campaignId, InventoryFile inventory)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(inventory);
        WriteJson(CampaignFile(campaignId, "inventory.json"), inventory);
    }

    /// <summary>Atomically writes <c>campaigns/&lt;campaignId&gt;/world.json</c>.</summary>
    public void WriteWorld(string campaignId, WorldState world)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(world);
        WriteJson(CampaignFile(campaignId, "world.json"), world);
    }

    /// <summary>Atomically writes <c>campaigns/&lt;campaignId&gt;/story/arc.json</c>.</summary>
    public void WriteArc(string campaignId, StoryArcFile arc)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(arc);
        WriteJson(Path.Combine(CampaignDir(campaignId), "story", "arc.json"), arc);
    }

    /// <summary>Atomically writes <c>campaigns/&lt;campaignId&gt;/story/script.json</c>.</summary>
    public void WriteScript(string campaignId, CampaignScript script)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(script);
        WriteJson(Path.Combine(CampaignDir(campaignId), "story", "script.json"), script);
    }

    /// <summary>Atomically writes <c>campaigns/&lt;campaignId&gt;/dialog/&lt;npcId&gt;.json</c>.</summary>
    public void WriteDialog(string campaignId, DialogFile dialog)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(dialog);
        ValidateId(dialog.NpcId, nameof(dialog.NpcId));
        WriteJson(DialogFilePath(campaignId, dialog.NpcId), dialog);
    }

    /// <summary>
    /// Atomically writes the dungeon map file through <see cref="DungeonFileIo"/>
    /// (indented, null members omitted). The record's own <c>Id</c> is written verbatim.
    /// </summary>
    public void WriteDungeon(string campaignId, string dungeonId, DungeonFile dungeon)
    {
        ValidateId(campaignId, nameof(campaignId));
        ValidateId(dungeonId, nameof(dungeonId));
        ArgumentNullException.ThrowIfNull(dungeon);
        WriteAtomically(DungeonFilePath(campaignId, dungeonId), DungeonFileIo.ToJson(dungeon));
    }

    /// <summary>
    /// Atomically writes the runtime state next to (never inside) the
    /// immutable map file. Guards run null-state first, then campaign/dungeon ids.
    /// </summary>
    public void WriteDungeonState(string campaignId, DungeonState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateId(campaignId, nameof(campaignId));
        ValidateId(state.DungeonId, nameof(state.DungeonId));
        WriteAtomically(DungeonStateFilePath(campaignId, state.DungeonId), DungeonStateIo.ToJson(state));
    }

    public CampaignMeta ReadCampaignMeta(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        return ReadJson<CampaignMeta>(CampaignFile(campaignId, "campaign.json"));
    }

    public PartyFile ReadParty(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        return ReadJson<PartyFile>(CampaignFile(campaignId, "party.json"));
    }

    public InventoryFile ReadInventory(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        return ReadJson<InventoryFile>(CampaignFile(campaignId, "inventory.json"));
    }

    public WorldState ReadWorld(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        return ReadJson<WorldState>(CampaignFile(campaignId, "world.json"));
    }

    public StoryArcFile ReadArc(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        return ReadJson<StoryArcFile>(Path.Combine(CampaignDir(campaignId), "story", "arc.json"));
    }

    public CampaignScript ReadScript(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        return ReadJson<CampaignScript>(Path.Combine(CampaignDir(campaignId), "story", "script.json"));
    }

    /// <summary>
    /// Reads the NPC dialog memory file. A MISSING file returns null (fresh
    /// NPC); a CORRUPT file throws <see cref="JsonException"/>.
    /// </summary>
    public DialogFile? ReadDialog(string campaignId, string npcId)
    {
        ValidateId(campaignId, nameof(campaignId));
        ValidateId(npcId, nameof(npcId));
        string path = DialogFilePath(campaignId, npcId);
        if (!File.Exists(path))
        {
            return null;
        }

        return ReadJson<DialogFile>(path);
    }

    public DungeonFile ReadDungeon(string campaignId, string dungeonId)
    {
        ValidateId(campaignId, nameof(campaignId));
        ValidateId(dungeonId, nameof(dungeonId));
        string path = DungeonFilePath(campaignId, dungeonId);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"The dungeon file does not exist: {path}", path);
        }

        return DungeonFileIo.FromJson(File.ReadAllText(path));
    }

    public DungeonState ReadDungeonState(string campaignId, string dungeonId)
    {
        ValidateId(campaignId, nameof(campaignId));
        ValidateId(dungeonId, nameof(dungeonId));
        string path = DungeonStateFilePath(campaignId, dungeonId);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"The dungeon state file does not exist: {path}", path);
        }

        return DungeonStateIo.FromJson(File.ReadAllText(path));
    }

    /// <summary>
    /// Projects every <c>campaign_*</c> directory into a
    /// <see cref="CampaignInfo"/> in ordinal id order. A missing/corrupt
    /// campaign.json is skipped silently; a missing/corrupt party.json
    /// degrades PartyAvgLevel to 0. Never throws.
    /// </summary>
    public IReadOnlyList<CampaignInfo> ListCampaigns()
    {
        string campaignsDir = Path.Combine(Root, "campaigns");
        if (!Directory.Exists(campaignsDir))
        {
            return [];
        }

        var infos = new List<CampaignInfo>();
        foreach (string dir in Directory.GetDirectories(campaignsDir))
        {
            // Enumerated directory names never contain separators, so the
            // id is guard-safe for ReadCampaignMeta/ReadParty.
            string id = Path.GetFileName(dir);
            if (!id.StartsWith("campaign_", StringComparison.Ordinal))
            {
                continue;
            }

            CampaignMeta meta;
            try
            {
                meta = ReadCampaignMeta(id);
            }
            catch (FileNotFoundException)
            {
                continue;
            }
            catch (JsonException)
            {
                continue;
            }

            infos.Add(new CampaignInfo(
                id, meta.Name, meta.Day, meta.Status, meta.CastleVariant,
                ReadPartyAvgLevel(id)));
        }

        infos.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return infos;
    }

    /// <summary>
    /// Floored average level of the ACTIVE party; 0 when party.json is
    /// missing/corrupt, the active list is null, or it is empty.
    /// </summary>
    private int ReadPartyAvgLevel(string campaignId)
    {
        PartyFile party;
        try
        {
            party = ReadParty(campaignId);
        }
        catch (FileNotFoundException)
        {
            return 0;
        }
        catch (JsonException)
        {
            return 0;
        }

        if (party.Active is null || party.Active.Count == 0)
        {
            return 0;
        }

        int total = 0;
        foreach (Character member in party.Active)
        {
            total += member.Level;
        }

        return total / party.Active.Count;
    }

    /// <summary>
    /// Points <c>campaigns/current</c> at <paramref name="campaignId"/> —
    /// written verbatim (no trailing newline) via the same atomic write.
    /// </summary>
    public void SetCurrentCampaign(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        WriteAtomically(Path.Combine(Root, "campaigns", "current"), campaignId);
    }

    /// <summary>The active campaign id, or null when the pointer file is missing or empty after trimming.</summary>
    public string? ReadCurrentCampaign()
    {
        string path = Path.Combine(Root, "campaigns", "current");
        if (!File.Exists(path))
        {
            return null;
        }

        string content = File.ReadAllText(path).Trim();
        return content.Length == 0 ? null : content;
    }

    private string CampaignDir(string campaignId) =>
        Path.Combine(Root, "campaigns", campaignId);

    private string CampaignFile(string campaignId, string fileName) =>
        Path.Combine(CampaignDir(campaignId), fileName);

    private string DungeonFilePath(string campaignId, string dungeonId) =>
        Path.Combine(CampaignDir(campaignId), "dungeons", $"{dungeonId}.json");

    private string DungeonStateFilePath(string campaignId, string dungeonId) =>
        Path.Combine(CampaignDir(campaignId), "dungeons", $"{dungeonId}.state.json");

    private string DialogFilePath(string campaignId, string npcId) =>
        Path.Combine(CampaignDir(campaignId), "dialog", $"{npcId}.json");

    private void WriteJson<T>(string path, T value) =>
        WriteAtomically(path, JsonSerializer.Serialize(value, Options));

    /// <summary>
    /// Atomic write: content goes to <c>&lt;path&gt;.tmp</c> in the same
    /// directory, then File.Move renames it onto the target with overwrite.
    /// On failure the .tmp is deleted (best effort) before rethrowing.
    /// </summary>
    private static void WriteAtomically(string path, string content)
    {
        string? directory = Path.GetDirectoryName(path);
        if (directory is not null)
        {
            Directory.CreateDirectory(directory);
        }

        string tempPath = path + ".tmp";
        try
        {
            File.WriteAllText(tempPath, content);
            File.Move(tempPath, path, overwrite: true);
        }
        catch
        {
            try
            {
                File.Delete(tempPath);
            }
            catch (Exception)
            {
            }

            throw;
        }
    }

    /// <summary>
    /// A missing file throws <see cref="FileNotFoundException"/>; a JSON
    /// <c>null</c> document throws <see cref="JsonException"/>.
    /// </summary>
    private static T ReadJson<T>(string path) where T : class
    {
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"The save file does not exist: {path}", path);
        }

        T? value = JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options);
        return value ?? throw new JsonException(
            $"The JSON document is null — expected a {typeof(T).Name} object: {path}");
    }

    private static void ValidateId(string id, string paramName)
    {
        if (string.IsNullOrEmpty(id))
        {
            throw new ArgumentException($"The {paramName} must be a non-empty id.", paramName);
        }

        if (id.Contains('/') || id.Contains('\\'))
        {
            throw new ArgumentException(
                $"The {paramName} must not contain path separators ('/' or '\\'): \"{id}\".",
                paramName);
        }
    }

    /// <summary>
    /// Resolves the default root from XDG_DATA_HOME, then HOME, then (on
    /// Windows) LOCALAPPDATA; throws <see cref="InvalidOperationException"/>
    /// when none is available. Creates no directory.
    /// </summary>
    private static string ResolveDefaultRoot()
    {
        string? xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        if (!string.IsNullOrEmpty(xdg))
        {
            return Path.Combine(xdg, "llm-rpg");
        }

        string? home = Environment.GetEnvironmentVariable("HOME");
        if (!string.IsNullOrEmpty(home))
        {
            return Path.Combine(home, ".local", "share", "llm-rpg");
        }

        // Windows shells launched from Explorer set neither XDG_DATA_HOME nor
        // HOME; fall back to %LOCALAPPDATA%\llm-rpg there.
        if (OperatingSystem.IsWindows())
        {
            string? localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
            if (string.IsNullOrEmpty(localAppData))
            {
                localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            }

            if (!string.IsNullOrEmpty(localAppData))
            {
                return Path.Combine(localAppData, "llm-rpg");
            }
        }

        throw new InvalidOperationException(
            "Neither XDG_DATA_HOME nor HOME is set — cannot resolve the default llm-rpg save "
            + "directory. Pass an explicit root to the SaveRepository constructor instead.");
    }
}
