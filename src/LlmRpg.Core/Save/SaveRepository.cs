using System.Text.Json;
using LlmRpg.Core.Models;

namespace LlmRpg.Core.Save;

// The save repository (spec §5.2, Appendix A.5): every persistent file of a
// campaign lives under one root — `$XDG_DATA_HOME/llm-rpg` when XDG_DATA_HOME
// is set and non-empty, else `$HOME/.local/share/llm-rpg` (the same XDG
// convention the headless harness uses) — in the exact A.5 layout:
//
//   campaigns/
//     current                     # text file: the active campaign id
//     <campaign_id>/
//       campaign.json             # CampaignMeta (name, premise, day, ...)
//       party.json                # PartyFile (active + guild reserves)
//       inventory.json            # InventoryFile (items, gold, amber shards)
//       world.json                # WorldState (flags, quests, dungeon index)
//       story/arc.json            # StoryArcFile (the full generated arc)
//       dialog/<npc_id>.json      # rolling NPC history + per-(npc,quest) excerpts (§13.5, M3 T1.4)
//       dungeons/<dungeon_id>.json # carved map files (§12.4, A.3 shape)
//       dungeons/<dungeon_id>.state.json # D1 runtime state, alongside the map file (§12.7)
//
// (The dialog/<npc_id>.json line — rolling NPC history + per-(npc,quest)
// excerpts, §13.5 — landed in M3 T1.4; POC 1 shipped without it.)
//
// ATOMIC WRITES (A.5's "atomic write (tmp + rename)"): every write — JSON
// files AND the campaigns/current pointer (documented choice: the pointer
// uses the same pattern as every other write) — writes `<target>.tmp` in the
// SAME directory and then renames it onto the target with
// File.Move(..., overwrite: true). A crash mid-write can never leave a
// half-written campaign file, and a successful write never leaves a .tmp
// behind; a failed write deletes its .tmp (best effort) before rethrowing.
//
// SERIALIZATION: campaign/party/inventory/world/arc/dialog files go through
// System.Text.Json with WriteIndented = true and otherwise the DEFAULT
// options — the models' [JsonPropertyName] attributes handle snake_case and
// nullable fields emit as JSON null (the T1.7 convention, unlike dungeons);
// dungeon files go through DungeonFileIo (T3.1 — indented, null members
// OMITTED, byte-stable round-trips).
//
// READERS: a missing file throws FileNotFoundException (the documented
// choice — File.Exists is checked first so the message names the path).
// ReadCurrentCampaign returns null when the pointer file is missing OR its
// trimmed content is empty (documented choice); otherwise the trimmed id.
// ReadDialog is the one reader that returns null on a missing file (a
// fresh NPC — D11, M3 T1.4) instead of throwing FileNotFoundException.
//
// CAMPAIGN LISTING (M2 T2.3, spec §5.1 "load old campaign", Appendix A.2):
// ListCampaigns() projects every campaigns/campaign_* DIRECTORY into a
// CampaignInfo (ordinal id order; the campaigns/current pointer FILE never
// matches — pattern + directory filter). A directory whose campaign.json
// is missing or corrupt is skipped SILENTLY and a missing/corrupt
// party.json degrades the average level to 0 — the list NEVER throws.
//
// ID GUARDS: campaignId/dungeonId/npcId must be non-empty and must not
// contain path separators ('/' or '\') — a basic traversal defense. POC
// ids are generated internally (campaign generators, T2.7 dungeon ids,
// the snake_case npc roster), so the guard is a safety net, not a
// validation layer.

/// <summary>
/// One row of <see cref="SaveRepository.ListCampaigns"/> — the title
/// screen's "load old campaign" list (spec §5.1, Appendix A.2): the id +
/// the meta fields the list shows (name, day, status, castle variant) and
/// the floored average level of the ACTIVE party. A projection of
/// campaign.json + party.json — never persisted itself (no JSON
/// attributes; the models in <c>Models/CampaignModels.cs</c> are).
/// </summary>
/// <param name="Id">The campaign id (the <c>campaign_*</c> directory name).</param>
/// <param name="Name">The campaign name (campaign.json).</param>
/// <param name="Day">The current day (campaign.json).</param>
/// <param name="Status">The campaign status (campaign.json).</param>
/// <param name="CastleVariant">The castle variant id (campaign.json).</param>
/// <param name="PartyAvgLevel">
/// The floored average level of the ACTIVE party members only (guild
/// reserves are the guild roster, §8.1 — excluded); 0 when party.json is
/// missing, corrupt or the active list is empty.
/// </param>
public record CampaignInfo(
    string Id,
    string Name,
    int Day,
    string Status,
    string CastleVariant,
    int PartyAvgLevel);

/// <summary>
/// The save repository — all file IO of the POC (spec §5.2, Appendix A.5):
/// campaign/party/inventory/world/story/dialog/dungeon files under
/// <c>&lt;root&gt;/campaigns/</c>, written atomically (tmp + rename) and
/// read back through the models' snake_case JSON attributes (dungeons via
/// <see cref="DungeonFileIo"/>).
/// </summary>
/// <remarks>
/// <para>
/// Root resolution (constructor argument <c>root</c> null/blank → default):
/// <c>$XDG_DATA_HOME/llm-rpg</c> when XDG_DATA_HOME is set and non-empty,
/// else <c>$HOME/.local/share/llm-rpg</c> (mirroring the headless harness's
/// XDG convention); when NEITHER environment variable is available the
/// constructor throws <see cref="InvalidOperationException"/> (the headless
/// harness falls back to "/root" — this repository does not; pass an
/// explicit root instead). The resolved root is exposed as <see cref="Root"/>
/// and used verbatim — no normalization.
/// </para>
/// <para>
/// Writers create their own directories idempotently (<see
/// cref="Directory.CreateDirectory"/> — which creates intermediate
/// directories too), so every writer works standalone; <see
/// cref="EnsureCampaignDir"/> is a convenience for setting up a campaign
/// skeleton up front.
/// </para>
/// <para>
/// <see cref="ListCampaigns"/> (M2 T2.3) projects the campaigns/ tree for
/// the title screen's "load old campaign" list (spec §5.1) — see the
/// method for the skip/degrade rules (the list never throws).
/// </para>
/// </remarks>
/// <param name="root">
/// The data root; null or blank → the resolved default (see above).
/// </param>
public sealed class SaveRepository(string? root = null)
{
    /// <summary>
    /// The resolved root directory: the constructor argument when non-blank,
    /// else <c>$XDG_DATA_HOME/llm-rpg</c> / <c>$HOME/.local/share/llm-rpg</c>
    /// (see <see cref="ResolveDefaultRoot"/>). All paths are relative to it.
    /// </summary>
    public string Root { get; } = string.IsNullOrWhiteSpace(root) ? ResolveDefaultRoot() : root;

    /// <summary>
    /// The serialization options for the campaign files: indented output,
    /// otherwise System.Text.Json defaults (the models' attributes handle
    /// snake_case; nullable fields emit as JSON null — the T1.7 convention).
    /// Created once; never mutated after initialization.
    /// </summary>
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    // ---- Campaign skeleton ----

    /// <summary>
    /// Creates <c>&lt;root&gt;/campaigns/</c> and
    /// <c>&lt;root&gt;/campaigns/&lt;campaignId&gt;/</c> (idempotent —
    /// <see cref="Directory.CreateDirectory"/> semantics). A convenience for
    /// callers that set up a campaign skeleton up front; every writer creates
    /// its own directories anyway.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="campaignId"/> is null/empty or contains a
    /// path separator.
    /// </exception>
    public void EnsureCampaignDir(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        Directory.CreateDirectory(Path.Combine(Root, "campaigns"));
        Directory.CreateDirectory(CampaignDir(campaignId));
    }

    // ---- Writers (atomic: <target>.tmp + File.Move overwrite) ----

    /// <summary>
    /// Atomically writes <c>campaigns/&lt;campaignId&gt;/campaign.json</c>
    /// (indented JSON, nulls emitted — the T1.7 convention).
    /// </summary>
    /// <exception cref="ArgumentException">Bad <paramref name="campaignId"/>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="meta"/> is null.</exception>
    public void WriteCampaignMeta(string campaignId, CampaignMeta meta)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(meta);
        WriteJson(CampaignFile(campaignId, "campaign.json"), meta);
    }

    /// <summary>
    /// Atomically writes <c>campaigns/&lt;campaignId&gt;/party.json</c>.
    /// </summary>
    /// <exception cref="ArgumentException">Bad <paramref name="campaignId"/>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="party"/> is null.</exception>
    public void WriteParty(string campaignId, PartyFile party)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(party);
        WriteJson(CampaignFile(campaignId, "party.json"), party);
    }

    /// <summary>
    /// Atomically writes <c>campaigns/&lt;campaignId&gt;/inventory.json</c>.
    /// </summary>
    /// <exception cref="ArgumentException">Bad <paramref name="campaignId"/>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="inventory"/> is null.</exception>
    public void WriteInventory(string campaignId, InventoryFile inventory)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(inventory);
        WriteJson(CampaignFile(campaignId, "inventory.json"), inventory);
    }

    /// <summary>
    /// Atomically writes <c>campaigns/&lt;campaignId&gt;/world.json</c>.
    /// </summary>
    /// <exception cref="ArgumentException">Bad <paramref name="campaignId"/>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="world"/> is null.</exception>
    public void WriteWorld(string campaignId, WorldState world)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(world);
        WriteJson(CampaignFile(campaignId, "world.json"), world);
    }

    /// <summary>
    /// Atomically writes <c>campaigns/&lt;campaignId&gt;/story/arc.json</c>
    /// (the <c>story/</c> subdirectory is created as needed).
    /// </summary>
    /// <exception cref="ArgumentException">Bad <paramref name="campaignId"/>.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="arc"/> is null.</exception>
    public void WriteArc(string campaignId, StoryArcFile arc)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(arc);
        WriteJson(Path.Combine(CampaignDir(campaignId), "story", "arc.json"), arc);
    }

    /// <summary>
    /// Atomically writes <c>campaigns/&lt;campaignId&gt;/story/script.json</c>
    /// — the pre-generated campaign state machine + dialogue script.
    /// </summary>
    public void WriteScript(string campaignId, CampaignScript script)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(script);
        WriteJson(Path.Combine(CampaignDir(campaignId), "story", "script.json"), script);
    }

    /// <summary>
    /// Atomically writes <c>campaigns/&lt;campaignId&gt;/dialog/
    /// &lt;npcId&gt;.json</c> — the NPC's dialog memory (§13.5's two
    /// stores; spec §5.2 reserves the path). The file name uses
    /// <c>file.NpcId</c>; the <c>dialog/</c> subdirectory is created
    /// lazily by the writer (the same CreateDirectory convention as
    /// every other writer — intermediate directories included). Roster
    /// ids are snake_case (assets/npcs.json pins them, a later card);
    /// the id guard is the same non-empty + no-separator defense as
    /// everywhere else — no further sanitization.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Bad <paramref name="campaignId"/> or bad <c>file.NpcId</c>.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="dialog"/> is null.</exception>
    public void WriteDialog(string campaignId, DialogFile dialog)
    {
        ValidateId(campaignId, nameof(campaignId));
        ArgumentNullException.ThrowIfNull(dialog);
        ValidateId(dialog.NpcId, nameof(dialog.NpcId));
        WriteJson(DialogFilePath(campaignId, dialog.NpcId), dialog);
    }

    /// <summary>
    /// Atomically writes <c>campaigns/&lt;campaignId&gt;/dungeons/
    /// &lt;dungeonId&gt;.json</c> through <see cref="DungeonFileIo"/> (the
    /// A.3 map-file shape — indented, null members omitted). The file name
    /// uses <paramref name="dungeonId"/>; the record's own <c>Id</c> field is
    /// written verbatim.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Bad <paramref name="campaignId"/> or <paramref name="dungeonId"/>.
    /// </exception>
    /// <exception cref="ArgumentNullException"><paramref name="dungeon"/> is null.</exception>
    public void WriteDungeon(string campaignId, string dungeonId, DungeonFile dungeon)
    {
        ValidateId(campaignId, nameof(campaignId));
        ValidateId(dungeonId, nameof(dungeonId));
        ArgumentNullException.ThrowIfNull(dungeon);
        WriteAtomically(DungeonFilePath(campaignId, dungeonId), DungeonFileIo.ToJson(dungeon));
    }

    /// <summary>
    /// Atomically writes <c>campaigns/&lt;campaignId&gt;/dungeons/
    /// &lt;dungeonId&gt;.state.json</c> through <see cref="DungeonStateIo"/>
    /// (D1 — the runtime state file stored alongside, never inside, the
    /// immutable map file, §12.7). The file name uses the record's own
    /// <c>DungeonId</c>; the guards run null-state first, then the id
    /// guards on <paramref name="campaignId"/> and <c>DungeonId</c>.
    /// </summary>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// Bad <paramref name="campaignId"/> or bad <c>state.DungeonId</c>.
    /// </exception>
    public void WriteDungeonState(string campaignId, DungeonState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        ValidateId(campaignId, nameof(campaignId));
        ValidateId(state.DungeonId, nameof(state.DungeonId));
        WriteAtomically(DungeonStateFilePath(campaignId, state.DungeonId), DungeonStateIo.ToJson(state));
    }

    // ---- Readers (FileNotFoundException when missing; ReadDialog → null — D11) ----

    /// <summary>
    /// Reads <c>campaigns/&lt;campaignId&gt;/campaign.json</c>.
    /// </summary>
    /// <exception cref="ArgumentException">Bad <paramref name="campaignId"/>.</exception>
    /// <exception cref="FileNotFoundException">The campaign file does not exist.</exception>
    public CampaignMeta ReadCampaignMeta(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        return ReadJson<CampaignMeta>(CampaignFile(campaignId, "campaign.json"));
    }

    /// <summary>
    /// Reads <c>campaigns/&lt;campaignId&gt;/party.json</c>.
    /// </summary>
    /// <exception cref="ArgumentException">Bad <paramref name="campaignId"/>.</exception>
    /// <exception cref="FileNotFoundException">The campaign file does not exist.</exception>
    public PartyFile ReadParty(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        return ReadJson<PartyFile>(CampaignFile(campaignId, "party.json"));
    }

    /// <summary>
    /// Reads <c>campaigns/&lt;campaignId&gt;/inventory.json</c>.
    /// </summary>
    /// <exception cref="ArgumentException">Bad <paramref name="campaignId"/>.</exception>
    /// <exception cref="FileNotFoundException">The campaign file does not exist.</exception>
    public InventoryFile ReadInventory(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        return ReadJson<InventoryFile>(CampaignFile(campaignId, "inventory.json"));
    }

    /// <summary>
    /// Reads <c>campaigns/&lt;campaignId&gt;/world.json</c>.
    /// </summary>
    /// <exception cref="ArgumentException">Bad <paramref name="campaignId"/>.</exception>
    /// <exception cref="FileNotFoundException">The campaign file does not exist.</exception>
    public WorldState ReadWorld(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        return ReadJson<WorldState>(CampaignFile(campaignId, "world.json"));
    }

    /// <summary>
    /// Reads <c>campaigns/&lt;campaignId&gt;/story/arc.json</c>.
    /// </summary>
    /// <exception cref="ArgumentException">Bad <paramref name="campaignId"/>.</exception>
    /// <exception cref="FileNotFoundException">The campaign file does not exist.</exception>
    public StoryArcFile ReadArc(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        return ReadJson<StoryArcFile>(Path.Combine(CampaignDir(campaignId), "story", "arc.json"));
    }

    /// <summary>
    /// Reads <c>campaigns/&lt;campaignId&gt;/story/script.json</c>.
    /// </summary>
    public CampaignScript ReadScript(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        return ReadJson<CampaignScript>(Path.Combine(CampaignDir(campaignId), "story", "script.json"));
    }

    /// <summary>
    /// Reads <c>campaigns/&lt;campaignId&gt;/dialog/&lt;npcId&gt;.json</c>.
    /// A MISSING file returns null — the documented deviation from the
    /// FileNotFoundException reader convention: a fresh NPC has no dialog
    /// memory yet (D11 — the scene's LoadDialog seeds null = fresh; the
    /// engine's persistence hook writes the file after the first
    /// successful turn). A CORRUPT file THROWS (JsonException —
    /// System.Text.Json, including a "null" document): the caller
    /// degrades (documented — a corrupt dialog file must not kill a
    /// session; re-seeding <see cref="DialogFile.Fresh"/> is the
    /// fallback). The id guard is the same non-empty + no-separator
    /// defense as every other reader (roster ids are snake_case —
    /// assets/npcs.json pins them, a later card).
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Bad <paramref name="campaignId"/> or <paramref name="npcId"/>.
    /// </exception>
    /// <exception cref="JsonException">The dialog file exists but is corrupt.</exception>
    public DialogFile? ReadDialog(string campaignId, string npcId)
    {
        ValidateId(campaignId, nameof(campaignId));
        ValidateId(npcId, nameof(npcId));
        string path = DialogFilePath(campaignId, npcId);
        if (!File.Exists(path))
        {
            return null; // D11 — a fresh NPC has no dialog file yet.
        }

        return ReadJson<DialogFile>(path);
    }

    /// <summary>
    /// Reads <c>campaigns/&lt;campaignId&gt;/dungeons/&lt;dungeonId&gt;.json</c>
    /// through <see cref="DungeonFileIo"/>.
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Bad <paramref name="campaignId"/> or <paramref name="dungeonId"/>.
    /// </exception>
    /// <exception cref="FileNotFoundException">The dungeon file does not exist.</exception>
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

    /// <summary>
    /// Reads <c>campaigns/&lt;campaignId&gt;/dungeons/&lt;dungeonId&gt;.state.json</c>
    /// through <see cref="DungeonStateIo"/> (D1 — the runtime state file,
    /// stored alongside the immutable map file).
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Bad <paramref name="campaignId"/> or <paramref name="dungeonId"/>.
    /// </exception>
    /// <exception cref="FileNotFoundException">The dungeon state file does not exist.</exception>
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

    // ---- Campaign listing (M2 T2.3 — spec §5.1 "load old campaign") ----

    /// <summary>
    /// Lists every campaign under <c>&lt;root&gt;/campaigns/</c> for the
    /// title screen's "load old campaign" (spec §5.1, Appendix A.2): the
    /// <c>campaign_*</c> DIRECTORIES (the campaigns/current pointer FILE
    /// never matches — pattern + directory filter), each projected to a
    /// <see cref="CampaignInfo"/> from its campaign.json, in ordinal id
    /// order. A directory whose campaign.json is MISSING or CORRUPT is
    /// skipped SILENTLY — the list NEVER throws. A missing campaigns/
    /// directory lists empty.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="CampaignInfo.PartyAvgLevel"/> is the floored average
    /// level of the ACTIVE party only (guild reserves are the guild
    /// roster, §8.1 — excluded); a missing OR corrupt party.json
    /// degrades it to 0 (the documented choice — the list never throws).
    /// </para>
    /// <para>
    /// Loading an old campaign is simply <see cref="SetCurrentCampaign"/>
    /// with the listed id — no separate loader (M2 adds no loading code).
    /// M2 has no completed campaigns (the epilogue lands in M6), so every
    /// listed campaign is loadable read-write; §5.1's read-only archive
    /// rule applies from M6 on.
    /// </para>
    /// </remarks>
    public IReadOnlyList<CampaignInfo> ListCampaigns()
    {
        string campaignsDir = Path.Combine(Root, "campaigns");
        if (!Directory.Exists(campaignsDir))
        {
            return []; // A missing campaigns/ directory lists empty.
        }

        var infos = new List<CampaignInfo>();
        foreach (string dir in Directory.GetDirectories(campaignsDir))
        {
            // Enumerated directory names never contain separators, so the
            // id is guard-safe for ReadCampaignMeta/ReadParty.
            string id = Path.GetFileName(dir);
            if (!id.StartsWith("campaign_", StringComparison.Ordinal))
            {
                continue; // Non-matching directories never list.
            }

            CampaignMeta meta;
            try
            {
                meta = ReadCampaignMeta(id);
            }
            catch (FileNotFoundException)
            {
                continue; // No campaign.json → not a campaign directory.
            }
            catch (JsonException)
            {
                continue; // Corrupt or null campaign.json — skip silently.
            }

            infos.Add(new CampaignInfo(
                id, meta.Name, meta.Day, meta.Status, meta.CastleVariant,
                ReadPartyAvgLevel(id)));
        }

        infos.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
        return infos;
    }

    /// <summary>
    /// The floored average level of a campaign's ACTIVE party (the
    /// <see cref="ListCampaigns"/> projection): 0 when party.json is
    /// MISSING or CORRUPT (the documented degrade — the list never
    /// throws) or the active list is empty; integer division floors
    /// (levels are ≥ 1 per §8.1, so truncation = floor). A null "active"
    /// list — System.Text.Json does not enforce the non-nullable
    /// annotation, so a hand-written party.json could carry one — also
    /// degrades to 0.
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
            return 0; // No party.json.
        }
        catch (JsonException)
        {
            return 0; // Corrupt or null party.json (documented degrade).
        }

        if (party.Active is null || party.Active.Count == 0)
        {
            return 0; // Null or empty active list.
        }

        int total = 0;
        foreach (Character member in party.Active)
        {
            total += member.Level;
        }

        return total / party.Active.Count;
    }

    // ---- The current-campaign pointer ----

    /// <summary>
    /// Points <c>campaigns/current</c> at <paramref name="campaignId"/>: the
    /// id is written VERBATIM (no trailing newline — documented choice), via
    /// the same atomic tmp + rename pattern as every other write (documented
    /// choice — the pointer is a file like any other).
    /// </summary>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="campaignId"/> is null/empty or contains a
    /// path separator (the same guard as the path-taking writers).
    /// </exception>
    public void SetCurrentCampaign(string campaignId)
    {
        ValidateId(campaignId, nameof(campaignId));
        WriteAtomically(Path.Combine(Root, "campaigns", "current"), campaignId);
    }

    /// <summary>
    /// The active campaign id, or null when <c>campaigns/current</c> is
    /// missing OR its trimmed content is empty (documented choice);
    /// otherwise the trimmed file content.
    /// </summary>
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

    // ---- Path helpers ----

    /// <summary><c>&lt;root&gt;/campaigns/&lt;campaignId&gt;/</c>.</summary>
    private string CampaignDir(string campaignId) =>
        Path.Combine(Root, "campaigns", campaignId);

    /// <summary><c>&lt;root&gt;/campaigns/&lt;campaignId&gt;/&lt;fileName&gt;</c>.</summary>
    private string CampaignFile(string campaignId, string fileName) =>
        Path.Combine(CampaignDir(campaignId), fileName);

    /// <summary><c>&lt;root&gt;/campaigns/&lt;campaignId&gt;/dungeons/&lt;dungeonId&gt;.json</c>.</summary>
    private string DungeonFilePath(string campaignId, string dungeonId) =>
        Path.Combine(CampaignDir(campaignId), "dungeons", $"{dungeonId}.json");

    /// <summary>
    /// <c>&lt;root&gt;/campaigns/&lt;campaignId&gt;/dungeons/&lt;dungeonId&gt;.state.json</c>
    /// (D1 — the runtime state file, next to the map file).
    /// </summary>
    private string DungeonStateFilePath(string campaignId, string dungeonId) =>
        Path.Combine(CampaignDir(campaignId), "dungeons", $"{dungeonId}.state.json");

    /// <summary>
    /// <c>&lt;root&gt;/campaigns/&lt;campaignId&gt;/dialog/&lt;npcId&gt;.json</c>
    /// (§13.5's per-NPC dialog file — M3 T1.4).
    /// </summary>
    private string DialogFilePath(string campaignId, string npcId) =>
        Path.Combine(CampaignDir(campaignId), "dialog", $"{npcId}.json");

    // ---- IO primitives ----

    /// <summary>
    /// Serializes <paramref name="value"/> with <see cref="Options"/> and
    /// writes it atomically to <paramref name="path"/>.
    /// </summary>
    private void WriteJson<T>(string path, T value) =>
        WriteAtomically(path, JsonSerializer.Serialize(value, Options));

    /// <summary>
    /// The atomic write (Appendix A.5's "atomic write (tmp + rename)"): the
    /// content goes to <c>&lt;path&gt;.tmp</c> in the SAME directory (created
    /// idempotently — writers work standalone), then
    /// <see cref="File.Move(string, string, bool)"/> renames it onto the
    /// target with overwrite. On failure the .tmp is deleted (best effort)
    /// before the original exception is rethrown — a .tmp never survives.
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
                // Best effort — the original exception is what matters.
            }

            throw;
        }
    }

    /// <summary>
    /// Reads and deserializes the JSON document at <paramref name="path"/>
    /// with <see cref="Options"/>. A missing file throws
    /// <see cref="FileNotFoundException"/> (the documented reader behavior);
    /// a <c>null</c> JSON document throws <see cref="JsonException"/>
    /// (mirroring <see cref="DungeonFileIo.FromJson"/>).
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

    /// <summary>
    /// The id guard (documented in the file header): non-empty, no path
    /// separators ('/' or '\') — a basic traversal defense for ids that are
    /// generated internally in the POC.
    /// </summary>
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
    /// The default root resolution (spec §5.2 / Appendix A.5 — the headless
    /// harness's XDG convention): <c>$XDG_DATA_HOME/llm-rpg</c> when
    /// XDG_DATA_HOME is set and non-empty, else
    /// <c>$HOME/.local/share/llm-rpg</c>; when NEITHER environment variable
    /// is available, <see cref="InvalidOperationException"/> (documented —
    /// the headless harness falls back to "/root"; this repository does not).
    /// Pure resolution — no directory is created here.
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
