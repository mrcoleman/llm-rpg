using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using LlmRpg.Core;
using LlmRpg.Core.Actions;
using LlmRpg.Core.Dungeons;
using LlmRpg.Core.Models;
using LlmRpg.Core.Save;
using LlmRpg.Core.Story;

namespace LlmRpg.Inference.Headless;

// Golden-harness section runner + sections for the M3 phase-2 action stack.
//
// The harness grows section by section: each phase-2 card APPENDS its own
// section (name + body) to the ordered list in Run(). Run() executes every
// section, prints a per-section pass/fail line, and returns the process exit
// code (0 = all green) — mirroring the Core.Tests runner's output style.
//
// Section bodies are pure string scans / structural checks over
// ActionGrammar.DialogArray (and, for later cards, the other phase-2 types).
// Real GBNF PARSING needs llama.cpp and is model-gated in T2.8 — these
// sections prove the STRUCTURE and ENUM PINNING without a model.

/// <summary>
/// Runs the M3 phase-2 golden sections (<c>--actions</c>) and reports the
/// outcome. A section is a named body; a failing check never aborts the run.
/// </summary>
public static class ActionGoldens
{
    // ---- failure tracking (house Checks style — Core's Checks lives in
    // another assembly, so the headless harness keeps its own counter) ----

    private static int failures;

    /// <summary>
    /// Executes every section in order and returns the process exit code
    /// (0 iff zero failures). <paramref name="live"/> (R9) feeds the
    /// model-gated live-model section (T2.8 — the LAST section): its R1
    /// opt-in gate decides whether the section runs or prints its skip line.
    /// </summary>
    public static int Run(LiveConfig live)
    {
        failures = 0;
        Console.WriteLine("[action-goldens] M3 phase-2 golden sections (--actions)");

        // Ordered section list — each later card APPENDS its own (name, run)
        // entry here (phase 2 is strictly sequential; the file grows).
        (string Name, Action Run)[] sections =
        [
            ("grammar-structure", GrammarStructure),   // T2.1
            ("context-caps", ContextCaps),             // T2.2
            ("prompt-render", PromptRender),           // T2.3
            ("roster-load", RosterLoad),               // T2.4
            ("action-engine", ActionEngine),           // T2.6
            ("request-async", RequestAsync),           // T2.7
            ("fallback-matrix", FallbackMatrix),       // M7 T3.3 — §13.1 chain + warmup (headless)
            ("live-model", () => LiveModel(live)),     // T2.8 — model-gated (R1 opt-in; LAST, R10)
        ];

        foreach (var (name, run) in sections)
        {
            RunSection(name, run);
        }

        Console.WriteLine(failures == 0
            ? $"[action-goldens] {sections.Length} section(s), 0 failure(s). OK"
            : $"[action-goldens] {sections.Length} section(s), {failures} failure(s).");
        return failures == 0 ? 0 : 1;
    }

    private static void RunSection(string name, Action body)
    {
        int before = failures;
        try
        {
            body();
        }
        catch (Exception ex)
        {
            // A throwing section counts as one failure — keep running the rest.
            Fail(name, $"threw {ex.GetType().Name}: {ex.Message}");
        }

        Console.WriteLine(failures == before
            ? $"[section] {name} … ok"
            : $"[section] {name} … FAIL");
    }

    // ---- assertion helpers (Core.Tests Checks style) ----

    private static void Check(bool cond, string what)
    {
        if (!cond)
        {
            Fail(what, "expected true, got false");
        }
    }

    private static void CheckEqual<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            Fail(what, $"expected {Format(expected)}, got {Format(actual)}");
        }
    }

    private static void Fail(string what, string detail)
    {
        failures++;
        Console.WriteLine($"[FAIL] {what}: {detail}");
    }

    private static string Format(object? value) =>
        value switch
        {
            null => "null",
            string s => $"\"{s}\"",
            _ => value.ToString() ?? "null",
        };

    // ==================================================================
    // Section: grammar-structure (T2.1)
    //
    // String/structural scans over ActionGrammar.DialogArray.Gbnf — the
    // grammar's ENCODING is proven by the dev-time semantic checker
    // (docs/plans/m3.md §13.6: "validated in the golden harness"); real
    // GBNF parsing lands model-gated in T2.8. These checks pin the structure
    // and the enum lists without a model.
    // ==================================================================

    private static void GrammarStructure()
    {
        string gbnf = ActionGrammar.DialogArray.Gbnf;
        var (defined, referenced) = ScanRules(gbnf);

        // (1) Every RHS-referenced rule is defined (name ::= ...).
        foreach (var name in referenced.OrderBy(x => x, StringComparer.Ordinal))
        {
            Check(defined.Contains(name), $"rule '{name}' is referenced but never defined");
        }

        // (2) No lookahead constructs — the GBNF '- "…"' form is absent.
        Check(!HasLookahead(gbnf), "grammar contains a lookahead construct (- \"…\")");

        // (3) The root/think/action-array rules are present (and root has the
        // §13.6 form).
        Check(defined.Contains("root"), "root rule is defined");
        Check(defined.Contains("think"), "think rule is defined");
        Check(defined.Contains("think-body"), "think-body rule is defined");
        Check(defined.Contains("action-array"), "action-array rule is defined");
        CheckEqual("ws think? ws action-array ws", GetRuleRhs(gbnf, "root"), "root rule form (§13.6)");

        // (4) All SEVEN action wire types appear (as quoted wire literals).
        // NB: the card text says "six action types" — give_item/take_item share
        // one §13.2 schema line but are distinct discriminators, so there are
        // seven (the handoff pins seven).
        string[] wireTypes =
        [
            "display_dialog", "set_flag", "give_item", "take_item",
            "create_dungeon", "add_quest", "complete_quest",
        ];
        foreach (var wire in wireTypes)
        {
            Check(gbnf.Contains(QuotedLit(wire)), $"wire type '{wire}' appears in the grammar");
        }

        // (5) mood/purpose enums match the pinned C# enum wire values —
        // T2.2 upgrade: reflected over the REAL Core enums (ActionMood /
        // FlagPurpose) with the SnakeCaseEnumConverter rule mirrored
        // (EnumWireValue below), instead of the literal lists T2.1 pinned
        // while the Inference→Core reference did not exist yet.
        CheckEnumRule(gbnf, "mood",
            Enum.GetValues<ActionMood>().Select(m => EnumWireValue(m.ToString())).ToArray());
        CheckEnumRule(gbnf, "purpose",
            Enum.GetValues<FlagPurpose>().Select(p => EnumWireValue(p.ToString())).ToArray());

        // (6) set_flag's value accepts true | false | "…" (§13.6).
        string? flagValue = GetRuleRhs(gbnf, "flag-value");
        Check(flagValue is not null, "flag-value rule is defined");
        string? setFlag = GetRuleRhs(gbnf, "action-set-flag");
        Check(setFlag is not null && setFlag.Contains("flag-value"),
            "action-set-flag's value field uses flag-value");
        if (flagValue is not null)
        {
            string[] branches = flagValue.Split('|').Select(b => b.Trim()).ToArray();
            Check(branches.Contains("\"true\""), "flag-value accepts the bare token true");
            Check(branches.Contains("\"false\""), "flag-value accepts the bare token false");
            Check(branches.Contains("string"), "flag-value accepts the string form");
        }

        // (7) M8 D-M8-1 — the think-budget slot chain: the bounded chain
        // REPLACED the old KMP think-body DFA (tb0..tb7); the chain's
        // boundary slot carries the shared transition signal (the identical
        // text the sidecar's --reasoning-budget-message injects). Structure
        // is pinned against the ActionGrammar constants — a change to either
        // fails here (the live-model section proves the semantics).
        CheckEqual("tc0", GetRuleRhs(gbnf, "think-body"), "think-body enters the budget chain (tc0)");
        Check(!defined.Contains("tb0"), "the old think-body DFA (tb0) is gone");
        Check(!defined.Contains("not-lt-slash"), "the DFA-only character classes are gone");
        Check(defined.Contains("not-lt"), "not-lt is defined (the chain's char class)");

        int budget = ActionGrammar.ThinkBudgetChars;
        Check(budget > 0, "ThinkBudgetChars is positive");
        // The chain: tc0..tc(budget-1) each optionally consume ONE not-lt
        // char and continue; tc(budget) is the mandatory message slot —
        // a think body that runs the budget is forced through the message.
        for (int k = 0; k < budget; k++)
        {
            CheckEqual($"(not-lt tc{k + 1})?", GetRuleRhs(gbnf, $"tc{k}"),
                $"think-budget slot tc{k}");
        }

        CheckEqual("think-budget-message", GetRuleRhs(gbnf, $"tc{budget}"),
            "the budget boundary slot is the message slot");
        CheckEqual("\"" + ActionGrammar.ThinkBudgetMessage + "\"",
            GetRuleRhs(gbnf, "think-budget-message"),
            "the budget message literal (the shared transition signal)");
        // The message must never carry '<' — a '<' inside it could complete
        // a premature '</think>' and desync ThinkStripper's first-occurrence
        // split (the message rides INSIDE the think block).
        Check(!ActionGrammar.ThinkBudgetMessage.Contains('<'),
            "the budget message carries no '<'");

        // (8) M8 R8.4 — the item-id enums (the request_work residual): the
        // grammar enumerates the CLOSED ItemCatalog set (the dialog context
        // carries no item list — §13.4 — and the R8.4 corpus burned the §20
        // gate on "unknown item '...'" copied from the schema placeholder).
        // item-id mirrors ItemCatalog.All EXACTLY (values + order — the same
        // reflection the grammar builds from); transfer-item-id adds the
        // validator's two transfer pseudo-ids ("gold"/"shards" — give/take
        // ONLY; quest reward items reject them); the three item_id fields
        // wire to the right rule.
        CheckEnumRule(gbnf, "item-id",
            ItemCatalog.All.Select(item => item.Id).ToArray());
        CheckEqual("item-id | \"gold\" | \"shards\"",
            GetRuleRhs(gbnf, "transfer-item-id"),
            "transfer-item-id = item-id + the transfer pseudo-ids");
        Check(GetRuleRhs(gbnf, "action-give-item")?.Contains("transfer-item-id") is true,
            "action-give-item's item_id uses transfer-item-id");
        Check(GetRuleRhs(gbnf, "action-take-item")?.Contains("transfer-item-id") is true,
            "action-take-item's item_id uses transfer-item-id");
        Check(GetRuleRhs(gbnf, "item")?.Contains("item-id") is true,
            "the reward item's item_id uses item-id (catalog ids only)");
    }

    // ==================================================================
    // Grammar parsing helpers (compact GBNF-subset lexer — rules, ::==,
    // alternation, sequence, * / ?, groups, string literals, char classes).
    // ==================================================================

    /// <summary>
    /// Splits the grammar into its defined rule names (left of <c>::=</c>) and
    /// its referenced rule names (identifiers on the right that are not string
    /// literals or char classes).
    /// </summary>
    private static (HashSet<string> Defined, HashSet<string> Referenced) ScanRules(string gbnf)
    {
        var defined = new HashSet<string>();
        var referenced = new HashSet<string>();
        var toks = Tokenize(gbnf);
        for (int i = 0; i < toks.Count; i++)
        {
            if (toks[i].Kind != "id")
            {
                continue;
            }

            if (i + 1 < toks.Count && toks[i + 1].Kind == "::=")
            {
                defined.Add(toks[i].Val);
            }
            else
            {
                referenced.Add(toks[i].Val);
            }
        }

        return (defined, referenced);
    }

    private static List<(string Kind, string Val)> Tokenize(string gbnf)
    {
        var toks = new List<(string Kind, string Val)>();
        int i = 0, n = gbnf.Length;
        while (i < n)
        {
            char c = gbnf[i];
            if (c == '#')
            {
                while (i < n && gbnf[i] != '\n')
                {
                    i++;
                }
            }
            else if (c is ' ' or '\t' or '\r' or '\n')
            {
                i++;
            }
            else if (c == '"')
            {
                int start = i;
                i++;
                while (i < n && gbnf[i] != '"')
                {
                    if (gbnf[i] == '\\')
                    {
                        i++; // skip the escaped char
                    }

                    i++;
                }

                i++; // closing quote
                toks.Add(("str", gbnf.Substring(start, i - start)));
            }
            else if (c == '[')
            {
                int start = i;
                i++;
                while (i < n && gbnf[i] != ']')
                {
                    if (gbnf[i] == '\\')
                    {
                        i++; // skip the escaped char
                    }

                    i++;
                }

                i++; // closing ]
                toks.Add(("cls", gbnf.Substring(start, i - start)));
            }
            // String.StartsWith has no (string, int) overload, so check the
            // three chars ':' ':' '=' explicitly at index i.
            else if (i + 2 < n && gbnf[i] == ':' && gbnf[i + 1] == ':' && gbnf[i + 2] == '=')
            {
                toks.Add(("::=", "::="));
                i += 3;
            }
            else if (c is '|' or '*' or '?' or '+' or '(' or ')')
            {
                toks.Add(("op", c.ToString()));
                i++;
            }
            else if (char.IsLetter(c) || c == '_')
            {
                int start = i;
                while (i < n && (char.IsLetterOrDigit(gbnf[i]) || gbnf[i] == '_' || gbnf[i] == '-'))
                {
                    i++;
                }

                toks.Add(("id", gbnf.Substring(start, i - start)));
            }
            else
            {
                throw new InvalidOperationException($"unexpected char '{c}' at index {i} in the grammar");
            }
        }

        return toks;
    }

    /// <summary>
    /// True if the grammar contains a lookahead construct — a <c>-</c> followed
    /// by optional whitespace then a <c>"</c> (the <c>- "…"</c> form). Rule
    /// names use <c>-</c> before a letter and char-class ranges use <c>-</c>
    /// before a hex/backslash, so this signature only matches a genuine
    /// lookahead (GBNF has none).
    /// </summary>
    private static bool HasLookahead(string gbnf)
    {
        for (int i = 0; i < gbnf.Length; i++)
        {
            if (gbnf[i] != '-')
            {
                continue;
            }

            int j = i + 1;
            while (j < gbnf.Length && gbnf[j] is ' ' or '\t')
            {
                j++;
            }

            if (j < gbnf.Length && gbnf[j] == '"')
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// The right-hand side of <paramref name="ruleName"/> (the text after
    /// <c>::=</c>), trimmed; null when the rule is not defined.
    /// </summary>
    private static string? GetRuleRhs(string gbnf, string ruleName)
    {
        string prefix = ruleName + " ::=";
        foreach (string line in gbnf.Split('\n'))
        {
            if (line.StartsWith(prefix))
            {
                return line.Substring(prefix.Length).Trim();
            }
        }

        return null;
    }

    /// <summary>
    /// The GBNF string literal matching a QUOTED JSON wire token (the wire form
    /// includes the surrounding double quotes): <c>QuotedLit("chest")</c> is
    /// the literal for <c>"chest"</c>.
    /// </summary>
    private static string QuotedLit(string wire) => "\"" + "\\\"" + wire + "\\\"" + "\"";

    /// <summary>
    /// Extracts the bare wire value from a GBNF literal of the form
    /// <c>"\"value\""</c> (leading <c>"\"</c> and trailing <c>\""</c> wrap it).
    /// </summary>
    private static string ExtractWireValue(string literal)
    {
        string s = literal.Trim();
        if (s.Length < 6 || s[0] != '"' || s[1] != '\\' || s[2] != '"' ||
            s[^1] != '"' || s[^2] != '"' || s[^3] != '\\')
        {
            throw new InvalidOperationException($"unexpected enum literal: {literal}");
        }

        return s.Substring(3, s.Length - 6);
    }

    /// <summary>
    /// Checks that <paramref name="ruleName"/>'s alternatives are exactly the
    /// pinned wire values, in order.
    /// </summary>
    private static void CheckEnumRule(string gbnf, string ruleName, string[] pinned)
    {
        string? rhs = GetRuleRhs(gbnf, ruleName);
        if (rhs is null)
        {
            Fail(ruleName, "rule is not defined");
            return;
        }

        string[] actual = rhs.Split('|').Select(ExtractWireValue).ToArray();
        CheckEqual(pinned.Length, actual.Length, $"{ruleName} value count");
        for (int i = 0; i < Math.Min(pinned.Length, actual.Length); i++)
        {
            CheckEqual(pinned[i], actual[i], $"{ruleName} value [{i}]");
        }
    }

    /// <summary>
    /// The wire value of an enum member under the Core
    /// <c>SnakeCaseEnumConverter</c> rule ("MonsterParty" →
    /// "monster_party"): an underscore before each upper-case letter except
    /// the first, everything lower-cased. Single-word members (ActionMood)
    /// map to their lower-case form — the T2.2 reflection upgrade of the
    /// grammar-structure check (5) mirrors the converter instead of pinning
    /// literal lists.
    /// </summary>
    private static string EnumWireValue(string memberName)
    {
        var wire = new StringBuilder(memberName.Length + 4);
        for (int i = 0; i < memberName.Length; i++)
        {
            if (i > 0 && char.IsUpper(memberName[i]))
            {
                wire.Append('_');
            }

            wire.Append(char.ToLowerInvariant(memberName[i]));
        }

        return wire.ToString();
    }

    // ==================================================================
    // Section: context-caps (T2.2)
    //
    // String scans over ContextBuilder.Build's output. Three legs:
    //   (1) a seeded-campaign FIXTURE (CampaignFactory + SaveRepository on
    //       a Guid-named temp root — the CampaignFactoryTests pattern,
    //       cleaned per section) read back and built into a quest-topic
    //       input: every §13.4 block present, D13's gate half (REAL
    //       dungeon id + quest title + pending flag names verbatim), the
    //       progress block over a hand-built DungeonState;
    //   (2) OVERSIZED hand-built records (synthetic, not the fixture)
    //       prove the caps: 60 flags → 40, 12 quests → 8, 20 dungeons →
    //       12, 9 recent turns → 5 — plus the escaping set;
    //   (3) the topic matrix (quest_focus present for ask_quest/
    //       request_work, absent for the rest), the unknown-topic throw,
    //       EstimateTokens monotonicity/formula and determinism;
    //   (4) the M4 T4.2 seam: 6+ tagged exchanges through the REAL store
    //       (DialogMemory.Append → WriteDialog/ReadDialog) → the next
    //       turn's <recent_dialog> renders the LAST 5 (MaxRecentDialog),
    //       untagged turns never render; the D7 focus rule under M4's
    //       catalog (posted side quests don't steal focus) + its M4 T4.2
    //       extension (a ready_to_turn_in story quest stays focused — the
    //       §11.3 step 4 Ruler turn).
    // ==================================================================

    /// <summary>The fixture campaign name (CampaignFactoryTests' fixture name, reused shape).</summary>
    private const string FixtureCampaignName = "Test Campaign";

    /// <summary>The fixture premise (non-null; carried into campaign.json + the arc request).</summary>
    private const string FixturePremise = "The duke is dead; the roads are bandit-riddled.";

    /// <summary>The fixture seed — 12345 = 0x3039, so the id is campaign_00003039 (the CampaignFactoryTests fixture seed).</summary>
    private const long FixtureSeed = 12345;

    private static void ContextCaps()
    {
        string root = NewTempRoot();
        try
        {
            // ---- (1) the seeded fixture, read back through SaveRepository ----
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                FixtureCampaignName, FixturePremise, FixtureSeed, repo, null));

            CampaignMeta meta = repo.ReadCampaignMeta(summary.Id);
            PartyFile party = repo.ReadParty(summary.Id);
            InventoryFile inventory = repo.ReadInventory(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);
            StoryArcFile arc = repo.ReadArc(summary.Id);

            // Fixture facts (D10 + M4 D1/D9): quest 0 is the ONLY visible
            // ACTIVE quest — it is the focused quest (D7: first visible
            // active, world order). The story quests 1..N are hidden +
            // invisible; the 3 appended side quests are POSTED (visible +
            // hidden — the T2.2 seeding; the T4.2 test-drift fix: the M3
            // loop assumed every quest after 0 was invisible).
            Quest focusQuest = arc.Quests[0];
            CheckEqual("active", focusQuest.Status, "fixture: quest 0 status is active");
            Check(focusQuest.Visible, "fixture: quest 0 is visible");
            int postedSideQuests = 0;
            for (int i = 1; i < arc.Quests.Count; i++)
            {
                Quest quest = arc.Quests[i];
                if (quest.Kind == "story")
                {
                    Check(!quest.Visible && quest.Status == "hidden",
                        $"fixture: story quest {i} is hidden+invisible (D10)");
                }
                else
                {
                    postedSideQuests++;
                    Check(quest.Visible && quest.Status == "hidden",
                        $"fixture: side quest {i} is posted visible+hidden (D1/D9)");
                }
            }

            CheckEqual(3, postedSideQuests, "fixture: the 3 seeded side quests are posted (D9)");

            string realDungeonId = world.Dungeons[0].Id;
            Check(realDungeonId.StartsWith("dg_crypt_", StringComparison.Ordinal),
                $"fixture: quest 0's dungeon is the crypt starter theme ('{realDungeonId}')");

            // Quest-scoped dialog turns for the focused quest (§13.5's second
            // store) — 4 turns, under the cap; the builder takes the last
            // MaxRecentDialog AS-IS (no QuestId re-filtering — the caller
            // passes the excerpt store's turns).
            var dialog = new List<DialogTurn>
            {
                new("player", "The Ruler mentioned the crypt. What do you know?", 1, focusQuest.Id),
                new("castle_ruler", "Cold air rises from those stairs, traveler.", 1, focusQuest.Id),
                new("player", "Any rubies down there?", 1, focusQuest.Id),
                new("castle_ruler", "Rubies sleep in the dark below.", 2, focusQuest.Id),
            };

            // The focused dungeon's runtime state (D13) — hand-built: the
            // scene guards the missing state file in production.
            DungeonState progressState = new(
                Version: 1, DungeonId: realDungeonId, FloorIndex: 0, X: 0, Y: 0,
                Facing: 2, StepsTaken: 5,
                Visited: ["0:0,0", "0:1,0"], OpenedChests: [], UnlockedDoors: [],
                ClearedCells: ["0:1,0"], Flags: ["slain_probe_warden"]);

            var input = new DialogContextInput(
                meta, party, inventory, world, arc, dialog,
                "ask_quest", "What do you know about the crypt?",
                realDungeonId, progressState);
            string context = ContextBuilder.Build(input);

            // (a) every §13.4 block present (progress = D13's runtime block,
            //     appended after <player>).
            Check(context.Contains("<world "), "block: <world> present");
            Check(context.Contains("<flags>"), "block: <flags> present");
            Check(context.Contains("<quests>"), "block: <quests> present");
            Check(context.Contains("<dungeons>"), "block: <dungeons> present");
            Check(context.Contains("<themes>"), "block: <themes> present");
            Check(context.Contains("<quest_focus>"), "block: <quest_focus> present (ask_quest)");
            Check(context.Contains("<player topic=\"ask_quest\">"), "block: <player topic> present");
            Check(context.Contains("<progress "), "block: <progress> present (FocusDungeonState)");
            Check(context.EndsWith("do not repeat your previous reply.\n", StringComparison.Ordinal),
                "context: the final plain-language answer reminder closes the context");

            // (b) the world attributes mirror the read-back save state
            //     (invariants over the inputs — not magic outputs).
            Check(context.Contains($"day=\"{meta.Day}\""), "world: day mirrors campaign.json");
            Check(context.Contains($"time=\"{meta.Time}\""), "world: time mirrors campaign.json");
            Check(context.Contains($"gold=\"{inventory.Gold}\""), "world: gold mirrors inventory.json");
            Check(context.Contains($"shards=\"{inventory.AmberShards}\""), "world: shards mirrors inventory.json");
            int expectedAvg = party.Active.Count == 0
                ? 0
                : party.Active.Sum(character => character.Level) / party.Active.Count;
            Check(context.Contains($"party_avg_level=\"{expectedAvg}\""),
                "world: party_avg_level = floor mean of the active levels");

            // M8 story/dialogue depth: the <story> block renders the campaign's
            // book-progress (chapter 1, total story chapters, zero completed,
            // opening stage, current chapter title).
            int storyCount = arc.Quests.Count(q => q.Kind == "story");
            Check(context.Contains("<story "), "block: <story> present");
            Check(context.Contains($"<story chapter=\"1\" chapters=\"{storyCount}\" completed=\"0\" stage=\"opening\">"),
                "story: fresh campaign renders chapter 1 / all chapters / 0 completed / opening stage");
            Check(context.Contains($"<current n=\"1\" title=\"{focusQuest.Title}\"/>"),
                "story: the current chapter title renders in <story>");

            // (c) D13's gate half — REAL ids/title/flag names verbatim. NB:
            //     the stub's titles/descriptions/flag names carry no XML-
            //     escapable chars, so a verbatim Contains is sound here.
            Check(context.Contains($"d id=\"{realDungeonId}\""),
                "dungeons: the REAL dungeon id renders verbatim");
            Check(context.Contains(focusQuest.Title),
                "quests: the REAL quest title renders verbatim");
            Check(context.Contains(focusQuest.Description),
                "quests: the focused quest's description renders");
            Check(context.Contains("pending_flags=\""), "quests: pending_flags renders");
            foreach (FlagDecl decl in focusQuest.Flags)
            {
                Check(context.Contains(decl.Name),
                    $"quests: pending flag '{decl.Name}' renders verbatim");
            }

            // (d) the fixture's world shape: only quest 0 renders (the rest
            //     are hidden), every carved dungeon renders (the cap does
            //     not bite: arc length 4–8 ≤ 12), and the fresh campaign's
            //     flags block is empty.
            CheckEqual(1, CountOf(context, "<q id=\""),
                "fixture: only the visible active quest renders");
            CheckEqual(world.Dungeons.Count, CountOf(context, "<d id=\""),
                "fixture: every carved dungeon in the world index renders (under the cap)");
            Check(context.Contains("<flags></flags>"),
                "fixture: the fresh campaign's flags block is empty");

            // (e) the themes block carries the FULL catalog.
            foreach (ThemeDef theme in ThemeCatalog.V1)
            {
                Check(context.Contains($"t id=\"{theme.Id}\" name=\"{theme.DisplayName}\""),
                    $"themes: '{theme.Id}' renders with its display name");
            }

            // (f) recent_dialog: all 4 quest-scoped turns render (≤ cap).
            Check(context.Contains("<recent_dialog>"), "quest_focus: recent_dialog renders");
            CheckEqual(dialog.Count, CountOf(context, "<turn who=\""),
                "quest_focus: every input turn renders (under the cap)");
            Check(context.Contains("<turn who=\"player\">"), "quest_focus: player turns render");
            Check(context.Contains("<turn who=\"castle_ruler\">"), "quest_focus: npc turns render");

            // (g) progress: the counts + fired flag names (D13).
            Check(context.Contains($"progress dungeon=\"{realDungeonId}\""),
                "progress: the dungeon id renders");
            Check(context.Contains("visited=\"2\""), "progress: the visited count renders");
            Check(context.Contains("cleared=\"1\""), "progress: the cleared count renders");
            Check(context.Contains("fired=\"slain_probe_warden\""),
                "progress: the fired flag names render verbatim");

            // (h) determinism + the documented degradations: no progress
            //     block without state; the progress dungeon id falls back to
            //     the state's own.
            CheckEqual(context, ContextBuilder.Build(input),
                "determinism: same input → same string");
            Check(!ContextBuilder.Build(input with { FocusDungeonState = null }).Contains("<progress"),
                "progress: absent when FocusDungeonState is null");
            Check(ContextBuilder.Build(input with { FocusDungeonId = null })
                    .Contains($"progress dungeon=\"{realDungeonId}\""),
                "progress: the dungeon id falls back to the state's own");

            // (i) the topic matrix — quest_focus present ONLY for D12's
            //     quest-heavy set; absent for the other five topics.
            foreach (string topic in new[] { "greet", "ask_dungeon_hint", "rumors", "farewell", "free" })
            {
                Check(!ContextBuilder.Build(input with { TopicId = topic }).Contains("<quest_focus>"),
                    $"quest_focus: absent for topic '{topic}'");
            }

            foreach (string topic in new[] { "ask_quest", "request_work" })
            {
                Check(ContextBuilder.Build(input with { TopicId = topic }).Contains("<quest_focus>"),
                    $"quest_focus: present for topic '{topic}'");
            }

            // An unknown topic is a PROGRAMMER error — throws, naming the id.
            string? caught = null;
            try
            {
                ContextBuilder.Build(input with { TopicId = "not_a_topic" });
            }
            catch (ArgumentException ex)
            {
                caught = ex.Message;
            }

            Check(caught is not null && caught.Contains("not_a_topic", StringComparison.Ordinal),
                "unknown topic id throws ArgumentException, naming the id");

            // ---- (2) the caps — OVERSIZED hand-built records (synthetic,
            //      not the fixture): 60 flags → 40 (the TAIL survives —
            //      firing order: the newest window), 12 quests → 8 / 20
            //      dungeons → 12 (the FIRST survive — world/index order),
            //      9 recent turns → 5 (the LAST survive). Arc null also
            //      exercises the degradation path (empty titles,
            //      self-closing rows). ----
            var bigFlags = new List<string>(60);
            for (int i = 0; i < 60; i++)
            {
                bigFlags.Add($"flag_{i:00}");
            }

            var bigQuests = new List<QuestEntry>(12);
            for (int i = 0; i < 12; i++)
            {
                bigQuests.Add(new QuestEntry($"quest_entry_{i:00}", "active", true, $"dg_syn_{i:00}"));
            }

            var bigDungeons = new List<DungeonIndexEntry>(20);
            for (int i = 0; i < 20; i++)
            {
                bigDungeons.Add(new DungeonIndexEntry($"dg_syn_{i:00}", "crypt", 2, 5, "accessible"));
            }

            var bigDialog = new List<DialogTurn>(9);
            for (int i = 0; i < 9; i++)
            {
                bigDialog.Add(new DialogTurn("player", $"turn_{i:00}", 1));
            }

            var bigInput = new DialogContextInput(
                meta, party, inventory, new WorldState(bigFlags, bigQuests, bigDungeons),
                null, bigDialog, "ask_quest", null, null, null);
            string big = ContextBuilder.Build(bigInput);

            CheckEqual(ContextBuilder.MaxFlags, CountOf(big, "<f name=\""),
                "flags cap: 60 → MaxFlags rows");
            Check(big.Contains("flag_59"), "flags cap: the newest flag survives (tail window)");
            Check(!big.Contains("flag_19"), "flags cap: the dropped oldest flags do not render");

            CheckEqual(ContextBuilder.MaxQuests, CountOf(big, "<q id=\""),
                "quests cap: 12 → MaxQuests rows");
            Check(big.Contains("quest_entry_07"), "quests cap: the first quests survive (world order)");
            Check(!big.Contains("quest_entry_08"), "quests cap: the overflow quests do not render");

            CheckEqual(ContextBuilder.MaxDungeons, CountOf(big, "<d id=\""),
                "dungeons cap: 20 → MaxDungeons rows");
            Check(big.Contains("dg_syn_11"), "dungeons cap: the first dungeons survive (index order)");
            Check(!big.Contains("dg_syn_12"), "dungeons cap: the overflow dungeons do not render");

            CheckEqual(ContextBuilder.MaxRecentDialog, CountOf(big, "<turn who=\""),
                "recent_dialog cap: 9 → MaxRecentDialog turns");
            Check(big.Contains("turn_08"), "recent_dialog cap: the newest turns survive");
            Check(!big.Contains("turn_00"), "recent_dialog cap: the dropped turns do not render");

            // The null-arc degradation: empty titles + self-closing rows, and
            // the null-FreeText <player> renders an empty element.
            Check(big.Contains("title=\"\""), "arc degradation: missing arc renders empty titles");
            Check(big.Contains("<quest id=\"quest_entry_00\"/>"),
                "arc degradation: the focused quest row is self-closing without a description");
            Check(big.Contains("<player topic=\"ask_quest\"></player>"),
                "player: null FreeText renders an empty element");

            // ---- the escaping set (attribute AND text content) ----
            // NB: topic ask_quest + a visible active quest so the turn
            // renders inside <recent_dialog>; the apostrophe check rides
            // the who ATTRIBUTE (text content keeps ' raw — the card's
            // escape set is & < > " for text, ' in attributes only).
            var weirdInput = new DialogContextInput(
                meta, party, inventory,
                new WorldState(["probe&<flag>"],
                    [new QuestEntry("quest_weird", "active", true, "dg_weird")], []),
                null,
                [new DialogTurn("o'brien", "say <b> & \"go\"", 1)],
                "ask_quest", "free <text> & \"quoted\" 'text'", null, null);
            string weird = ContextBuilder.Build(weirdInput);
            Check(weird.Contains("name=\"probe&amp;&lt;flag&gt;\""),
                "escaping: the flag name escapes & < >");
            Check(weird.Contains("who=\"o&apos;brien\""),
                "escaping: the attribute apostrophe escapes");
            Check(weird.Contains("say &lt;b&gt; &amp; &quot;go&quot;"),
                "escaping: the turn text escapes & < > \"");
            Check(weird.Contains("free &lt;text&gt; &amp; &quot;quoted&quot; 'text'"),
                "escaping: the player text escapes (& < > \" — the apostrophe stays raw in text)");
            Check(!weird.Contains("probe&<flag>"),
                "escaping: no raw unsafe chars leak into the flag name");
            Check(!weird.Contains("who=\"o'brien\""),
                "escaping: no raw apostrophe leaks into the who attribute");

            // ---- (3) EstimateTokens: the documented ceil(chars/4) formula,
            //      monotone in input size ----
            CheckEqual(0, ContextBuilder.EstimateTokens(string.Empty), "estimate: empty → 0");
            CheckEqual(1, ContextBuilder.EstimateTokens("abcd"), "estimate: 4 chars → 1");
            CheckEqual(2, ContextBuilder.EstimateTokens("abcde"), "estimate: 5 chars → 2 (ceil)");
            int previous = 0;
            for (int length = 0; length <= 4000; length += 137)
            {
                string probe = new('x', length);
                int estimate = ContextBuilder.EstimateTokens(probe);
                Check(estimate >= previous, $"estimate: monotone at {length} chars");
                CheckEqual((length + 3) / 4, estimate, $"estimate: ceil(chars/4) at {length} chars");
                previous = estimate;
            }

            // ---- (4) M4 T4.2 seam — §13.5 tagged excerpts feed
            //      <recent_dialog> (last-5 window) + the extended D7 focus
            //      rule under M4's catalog quests (ready_to_turn_in) ----
            {
                // The focus rule under M4's catalog: quest 0 is the first
                // visible active quest; the 3 posted side quests
                // (visible+hidden, appended after the story loop) never steal
                // the focus.
                CheckEqual(focusQuest.Id, world.Quests[0].Id,
                    "focus: the fixture's focused quest is world entry 0");
                Check(context.Contains($"<quest id=\"{focusQuest.Id}\""),
                    "focus: <quest_focus> renders the focused quest (quest 0)");
                foreach (Quest side in arc.Quests.Where(quest => quest.Kind == "side"))
                {
                    Check(side.Visible && side.Status == "hidden",
                        $"focus: side quest '{side.Id}' is posted (visible+hidden)");
                    Check(!context.Contains($"<quest id=\"{side.Id}\""),
                        $"focus: posted side quest '{side.Id}' does not steal focus");
                }

                // 6 tagged exchanges (12 turns) through the REAL store
                // (DialogMemory.Append) + 2 untagged turns; round-trip via
                // WriteDialog/ReadDialog; the read-back excerpt is what the
                // next turn passes as RecentQuestDialog.
                const string dialogNpc = "castle_ruler";
                const int maxRolling = 20;
                const int maxPerQuest = 20;
                DialogFile dialogFile = DialogFile.Fresh(dialogNpc);
                var taggedTurns = new List<DialogTurn>();
                for (int i = 0; i < 6; i++)
                {
                    var player = new DialogTurn("player", $"tagged_question_{i:00}", meta.Day, focusQuest.Id);
                    var npcTurn = new DialogTurn(dialogNpc, $"tagged_answer_{i:00}", meta.Day, focusQuest.Id);
                    taggedTurns.Add(player);
                    taggedTurns.Add(npcTurn);
                    dialogFile = DialogMemory.Append(dialogFile, player, maxRolling, maxPerQuest);
                    dialogFile = DialogMemory.Append(dialogFile, npcTurn, maxRolling, maxPerQuest);
                }

                dialogFile = DialogMemory.Append(
                    dialogFile, new DialogTurn("player", "untagged_small_talk_p", meta.Day), maxRolling, maxPerQuest);
                dialogFile = DialogMemory.Append(
                    dialogFile, new DialogTurn(dialogNpc, "untagged_small_talk_n", meta.Day), maxRolling, maxPerQuest);

                repo.WriteDialog(summary.Id, dialogFile);
                DialogFile? readBack = repo.ReadDialog(summary.Id, dialogNpc);
                Check(readBack is not null, "seam: the tagged dialog file round-trips through WriteDialog/ReadDialog");
                CheckEqual(1, readBack!.QuestExcerpts.Count, "seam: one quest excerpt after the store round-trip");
                QuestExcerpt excerpt = readBack.QuestExcerpts[0];
                CheckEqual(focusQuest.Id, excerpt.QuestId, "seam: the excerpt is keyed by the focused quest id");
                CheckEqual(taggedTurns.Count, excerpt.Turns.Count,
                    "seam: all 6 tagged exchanges (12 turns) survive the store");
                Check(excerpt.Turns.All(t => t.QuestId == focusQuest.Id),
                    "seam: every excerpt turn carries the tag through JSON");
                Check(!excerpt.Turns.Any(t => t.Text.StartsWith("untagged_", StringComparison.Ordinal)),
                    "seam: untagged exchanges never enter the excerpt");
                Check(readBack.Rolling.Any(t => t.Text == "untagged_small_talk_p"),
                    "seam: untagged exchanges stay rolling-record-only");

                // The next turn: the read-back excerpt feeds <recent_dialog>
                // and ContextBuilder keeps the LAST MaxRecentDialog turns (5).
                var nextTurnInput = new DialogContextInput(
                    meta, party, inventory, world, arc, excerpt.Turns,
                    "ask_quest", "What do you know about the crypt?", null, null);
                string nextContext = ContextBuilder.Build(nextTurnInput);
                Check(nextContext.Contains("<recent_dialog>"),
                    "seam: the tagged excerpt feeds <recent_dialog> on the next turn");
                CheckEqual(ContextBuilder.MaxRecentDialog, CountOf(nextContext, "<turn who=\""),
                    "seam: 6+ tagged exchanges → the last MaxRecentDialog (5) turns render");
                Check(nextContext.Contains("tagged_answer_05"),
                    "seam: the newest tagged turn renders in <recent_dialog>");
                Check(!nextContext.Contains("tagged_question_01"),
                    "seam: older tagged turns drop out of the last-5 window");
                Check(!nextContext.Contains("untagged_small_talk"),
                    "seam: untagged rolling turns never render in <recent_dialog>");

                // The extended D7 focus rule (§11.3 step 4): EvaluateQuests
                // promotes quest 0 to ready_to_turn_in when its flags fire;
                // the focused quest (and its <recent_dialog>) stays quest 0.
                WorldState firedWorld = world;
                foreach (FlagDecl decl in focusQuest.Flags)
                {
                    firedWorld = QuestOps.SetFlag(firedWorld, decl.Name);
                }

                WorldState readyWorld = QuestOps.EvaluateQuests(arc, firedWorld);
                CheckEqual("ready_to_turn_in", readyWorld.Quests[0].Status,
                    "step 4: the fired flags promote quest 0 to ready_to_turn_in");
                string readyContext = ContextBuilder.Build(nextTurnInput with { World = readyWorld });
                Check(readyContext.Contains("<quest_focus>"),
                    "step 4: <quest_focus> renders for a ready_to_turn_in focus quest (M4 T4.2 extension)");
                Check(readyContext.Contains($"<quest id=\"{focusQuest.Id}\""),
                    "step 4: the ready_to_turn_in quest is the focused quest");
                Check(readyContext.Contains("<recent_dialog>"),
                    "step 4: <recent_dialog> renders under the extended focus rule");

                // No focusable quest (quest 0 completed, successor hidden):
                // <quest_focus> is omitted (the documented degradation).
                var completedQuests = new List<QuestEntry>(world.Quests.Count);
                for (int i = 0; i < world.Quests.Count; i++)
                {
                    completedQuests.Add(i == 0 ? world.Quests[i] with { Status = "completed" } : world.Quests[i]);
                }

                WorldState completedWorld = world with { Quests = completedQuests };
                string completedContext = ContextBuilder.Build(nextTurnInput with { World = completedWorld });
                Check(!completedContext.Contains("<quest_focus>"),
                    "no focusable quest: <quest_focus> is omitted");

                // M8 story/dialogue depth: completing all but the final story
                // chapter resolves the "final" stage; completing every story
                // chapter resolves "complete"; the <story> block counts done
                // chapters and carries the stage.
                List<Quest> storyArc = [.. arc.Quests.Where(q => q.Kind == "story")];
                var finalEntries = new List<QuestEntry>(world.Quests.Count);
                for (int i = 0; i < world.Quests.Count; i++)
                {
                    QuestEntry entry = world.Quests[i];
                    int storyIndex = storyArc.FindIndex(q => q.Id == entry.Id);
                    if (storyIndex >= 0)
                    {
                        bool isLastStory = storyIndex == storyArc.Count - 1;
                        finalEntries.Add(entry with
                        {
                            Status = isLastStory ? "active" : "completed",
                            Visible = isLastStory,
                        });
                    }
                    else
                    {
                        finalEntries.Add(entry);
                    }
                }

                WorldState finalWorld = world with { Quests = finalEntries };
                CheckEqual(CampaignStage.Final, ContextBuilder.ResolveStage(arc, finalWorld),
                    "story: all-but-final completed resolves the Final stage");
                string finalStoryContext = ContextBuilder.Build(nextTurnInput with { World = finalWorld });
                Check(finalStoryContext.Contains("stage=\"final\"")
                        && finalStoryContext.Contains($"completed=\"{storyArc.Count - 1}\""),
                    "story: the Final stage appends the final-conflict stance context");
                CheckEqual(storyArc.Count - 1, CountOf(finalStoryContext, "<done n=\""),
                    "story: <done> rows cover every completed chapter");
                Check(finalStoryContext.Contains(storyArc[^1].Title, StringComparison.Ordinal),
                    "story: the current (final) chapter title renders in <story>");

                var allDoneEntries = new List<QuestEntry>(world.Quests.Count);
                for (int i = 0; i < world.Quests.Count; i++)
                {
                    QuestEntry entry = world.Quests[i];
                    allDoneEntries.Add(storyArc.Any(q => q.Id == entry.Id)
                        ? entry with { Status = "completed", Visible = true }
                        : entry);
                }

                WorldState allDoneWorld = world with { Quests = allDoneEntries };
                CheckEqual(CampaignStage.Complete, ContextBuilder.ResolveStage(arc, allDoneWorld),
                    "story: every story chapter completed resolves the Complete stage");
                Check(ContextBuilder.Build(nextTurnInput with { World = allDoneWorld })
                        .Contains("stage=\"complete\""),
                    "story: the Complete stage renders in the <story> block");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ---- section helpers ----

    /// <summary>A Guid-named temp root path under GetTempPath()/opencode (NOT created — the section creates it; the CampaignFactoryTests pattern).</summary>
    private static string NewTempRoot() =>
        Path.Combine(Path.GetTempPath(), "opencode", "llm-rpg-actiongoldens-" + Guid.NewGuid().ToString("N"));

    /// <summary>Removes the temp root if it exists.</summary>
    private static void CleanupTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>
    /// The number of NON-OVERLAPPING <paramref name="needle"/> occurrences
    /// in <paramref name="haystack"/> (ordinal).
    /// </summary>
    private static int CountOf(string haystack, string needle)
    {
        int count = 0;
        int index = 0;
        while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    // ==================================================================
    // Section: prompt-render (T2.3)
    //
    // Pure string scans over PromptTemplates' §13.3 render — no files, no
    // model (pure string work):
    //   (1) the FULL profile (all seven fields set): the identity clause
    //       renders name/role/town/persona, the voice clause renders the
    //       tone hint + the length rule, the shared §13.3 block renders
    //       verbatim (JSON-array-only rule, all seven wire types —
    //       give_item/take_item share one schema line, Rules lines, PLUS
    //       the M8 new_dungeon IFF rule — R8.4's §13.3 addition),
    //       ActionSchemaBlock is a verbatim substring, trailing "\n";
    //   (2) DEGRADATION (D5): the 3-arg legacy profile drops the role
    //       segment (no double comma) and the tone clause (the length rule
    //       stays), schema block intact;
    //   (3) determinism: same profile → same string; different profiles →
    //       different strings;
    //   (4) the constants: TownName == "Valoria" (§7), ActionSchemaBlock
    //       non-empty, carrying the shared rules line + the M8 new_dungeon
    //       IFF rule.
    // ==================================================================

    private static void PromptRender()
    {
        // ---- (1) the full profile: all seven fields set ----
        var full = new NpcProfile(
            "Bran",
            "A seasoned adventurer who knows every road out of town. Stay in character.",
            ["Bran studies the map on the counter."],
            Id: "guildmaster",
            Role: "Guildmaster",
            ToneHint: "gruff but warm, measured mercantile cadence",
            ThinkingFlavor: "Bran squints at the map…");
        string prompt = PromptTemplates.DialogSystemPrompt(full);
        string[] lines = prompt.Split('\n');

        // Clause 1 — identity: name, role, town, persona (exact line pin —
        // also pins "no double comma" for the non-degraded shape).
        CheckEqual(
            $"You are {full.Name}, {full.Role} in {PromptTemplates.TownName}. {full.Persona}",
            lines[0], "full: the identity clause renders name/role/town/persona");

        // Clause 2 — voice: the tone hint + the longer-dialogue rule (exact line pin).
        CheckEqual(
            $"Speak in your voice: {full.ToneHint}. {PromptTemplates.DialogLengthRule}",
            lines[1], "full: the voice clause renders the tone hint + the longer-dialogue rule");
        Check(lines[1].Contains("4 to 6 full sentences", StringComparison.Ordinal)
                && lines[1].Contains("point of view", StringComparison.Ordinal)
                && !lines[1].Contains("40 words", StringComparison.Ordinal),
            "full: the length rule allows multi-sentence point-of-view replies (M8 story/dialogue depth)");

        // Clause 3 — the campaign-stage stance clause (single-arg = opening).
        CheckEqual(PromptTemplates.StageInstruction(CampaignStage.Opening),
            lines[2], "full: the campaign-stage stance clause renders (opening default)");

        // The blank line separating the profile clauses from the shared block.
        CheckEqual(string.Empty, lines[3], "full: blank line before the schema block");

        // The shared §13.3 block — verbatim.
        Check(prompt.Contains("You reply ONLY as a JSON array"),
            "full: the JSON-array-only rule renders");
        string[] schemaLabels =
        [
            "display_dialog:", "set_flag:", "add_quest:",
            "give_item / take_item:", "create_dungeon:", "complete_quest:",
        ];
        foreach (string label in schemaLabels)
        {
            // Seven wire types: give_item/take_item share one schema line
            // (the T2.1 NB applies to the prompt's schema block too).
            Check(prompt.Contains(label), $"full: schema wire type '{label.TrimEnd(':')}' renders");
        }

        Check(prompt.Contains("Rules: use ONLY ids from the lists below"),
            "full: the Rules lines render");
        Check(prompt.Contains("never invent themes, items, or bosses"),
            "full: the no-invention rule renders");
        // M8 R8.4 — the new_dungeon IFF rule: the M8 addition to the §13.3
        // block (the skeleton never stated the §13.2 wire schema's IFF rule;
        // the R8.4 corpus burned the gate on the model copying new_dungeon
        // onto a KNOWN dungeon id).
        Check(prompt.Contains("new_dungeon block is required ONLY when its dungeon is"),
            "full: the new_dungeon IFF rule renders (M8 R8.4)");
        Check(prompt.Contains(PromptTemplates.ActionSchemaBlock),
            "full: ActionSchemaBlock is a verbatim substring of the prompt");
        Check(prompt.EndsWith("\n", StringComparison.Ordinal),
            "full: the prompt ends with a trailing newline (documented convention)");

        // §13.3's skeleton has NO flavor slot — ThinkingFlavor is §16 scene
        // sugar (T3.3), never the system prompt.
        Check(full.ThinkingFlavor is not null && !prompt.Contains(full.ThinkingFlavor),
            "full: ThinkingFlavor never leaks into the system prompt");

        // ---- (2) degradation: the 3-arg legacy profile (D5) ----
        var legacy = new NpcProfile(
            "maren",
            "You are Maren, a weathered blacksmith. Stay in character.",
            ["Maren glances up from the anvil."]);
        string degraded = PromptTemplates.DialogSystemPrompt(legacy);
        string[] degradedLines = degraded.Split('\n');

        // No role segment, no double comma (exact line pin).
        CheckEqual(
            $"You are {legacy.Name} in {PromptTemplates.TownName}. {legacy.Persona}",
            degradedLines[0], "degraded: the identity clause drops the role segment");

        // The tone clause drops; the longer-dialogue rule stays as its own sentence.
        CheckEqual(PromptTemplates.DialogLengthRule,
            degradedLines[1], "degraded: the tone clause drops, the length rule stays");
        Check(!degraded.Contains("Speak in your voice"),
            "degraded: the voice clause is gone");
        Check(degraded.Contains(PromptTemplates.ActionSchemaBlock),
            "degraded: the schema block is intact");
        Check(prompt.Contains(PromptTemplates.DialogReplyRule)
                && prompt.Contains(PromptTemplates.DialogQuestionRule)
                && prompt.EndsWith(PromptTemplates.DialogQuestionRule + "\n", StringComparison.Ordinal),
            "full: the dialogue reply + question-routing reminders close the prompt");
        Check(PromptTemplates.DialogQuestionRule.Contains("ACTUAL question", StringComparison.Ordinal)
                && PromptTemplates.DialogQuestionRule.Contains("Do NOT repeat", StringComparison.Ordinal)
                && PromptTemplates.DialogQuestionRule.Contains("request_work", StringComparison.Ordinal)
                && PromptTemplates.DialogQuestionRule.Contains("ask_dungeon_hint", StringComparison.Ordinal),
            "question rule: answers the <player> question by topic and forbids repeating the previous answer");

        // M8 story/dialogue depth: the stage clause changes with the campaign
        // stage — opening treats the party as unknowns; final points proven
        // heroes toward the final conflict.
        string finalPrompt = PromptTemplates.DialogSystemPrompt(full, CampaignStage.Final);
        Check(finalPrompt.Contains("final chapter", StringComparison.Ordinal)
                && finalPrompt.Contains("final conflict", StringComparison.Ordinal)
                && !string.Equals(finalPrompt, prompt, StringComparison.Ordinal),
            "stage: the final stage adds the final-conflict stance clause");
        Check(PromptTemplates.StageInstruction(CampaignStage.Opening).Contains("unknown guild members", StringComparison.Ordinal),
            "stage: the opening stage treats the party as unknown guild members");
        Check(PromptTemplates.StageInstruction(CampaignStage.Early).Contains("early chapters", StringComparison.Ordinal),
            "stage: the early stage acknowledges newcomers still learning");
        Check(PromptTemplates.StageInstruction(CampaignStage.Late).Contains("heroes", StringComparison.Ordinal),
            "stage: the late stage recognizes growing hero reputation");
        Check(PromptTemplates.StageInstruction(CampaignStage.Final).Contains("final conflict", StringComparison.Ordinal),
            "stage: the final stage points toward the final conflict");
        Check(new RaonOptions().ContextSize >= 32768,
            "context: the default model context window is at least 32k (owner directive)");

        // ---- (3) determinism + profile sensitivity ----
        CheckEqual(prompt, PromptTemplates.DialogSystemPrompt(full),
            "determinism: same profile → same string");
        CheckEqual(finalPrompt, PromptTemplates.DialogSystemPrompt(full, CampaignStage.Final),
            "determinism: same profile + stage → same string");
        NpcProfile other = full with { Name = "Thessaly", Role = "Innkeeper" };
        Check(!string.Equals(prompt, PromptTemplates.DialogSystemPrompt(other), StringComparison.Ordinal),
            "determinism: different profiles → different strings");

        // ---- (4) the constants ----
        CheckEqual("Valoria", PromptTemplates.TownName, "TownName is Valoria (§7)");
        Check(PromptTemplates.ActionSchemaBlock.Length > 0, "ActionSchemaBlock is non-empty");
        Check(PromptTemplates.ActionSchemaBlock.Contains("Rules: use ONLY ids from the lists below"),
            "ActionSchemaBlock carries the shared rules line");
        Check(PromptTemplates.ActionSchemaBlock.Contains("carries no new_dungeon"),
            "ActionSchemaBlock carries the new_dungeon IFF rule (the M8 §13.3 addition)");
    }

    // ==================================================================
    // Section: roster-load (T2.4)
    //
    // The D6 roster + NpcRoster loader — pure file/string work, no model,
    // no window:
    //   (1) LoadDefault resolves from the repo (the dev walk-up finds
    //       assets/npcs.json from the bin dir) — non-null, 10 profiles;
    //   (2) the id set == the 10 pinned §7/D6 ids (the set's size proves
    //       uniqueness), castle ids exactly the §7.1 pin;
    //   (3) every profile carries the D6 shape: non-empty Id/Name/Role/
    //       ToneHint/Persona/ThinkingFlavor + ≥2 non-empty canned lines —
    //       the card's four hard fields (name/persona/canned_lines/
    //       thinking_flavor) plus the D6-shape extras (id/role/tone_hint),
    //       documented;
    //   (4) Load on a malformed temp file throws naming the path;
    //   (5) Load on a duplicate-id temp file throws (the loader names the
    //       id + both colliding entries).
    // ==================================================================

    /// <summary>
    /// The §7/D6 pinned roster ids — canonical §7 location order (guild hall
    /// → inn → tavern → cathedral → castle). The roster file pins these ids;
    /// the section pins them here (the two must agree).
    /// </summary>
    private static readonly string[] PinnedRosterIds =
    [
        "guildmaster", "innkeeper", "inn_patron", "barkeep", "drunkard",
        "veteran_patron", "priest", "castle_ruler", "castle_warden", "castle_sage",
    ];

    private static void RosterLoad()
    {
        // ---- (1) LoadDefault resolves in-repo (the dev walk-up) ----
        IReadOnlyList<NpcProfile>? roster = NpcRoster.LoadDefault();
        Check(roster is not null, "LoadDefault resolves the repo roster (dev walk-up from the bin dir)");
        if (roster is null)
        {
            return;
        }

        CheckEqual(10, roster.Count, "roster: 10 NPCs (the §7/D6 enumerated cast)");

        // ---- (2) the id set: the pinned ids, unique; castle ids = §7.1 ----
        // Set size 10 + every pinned id present ⇒ the sets are equal (a
        // duplicate id shrinks the set; an extra id inflates it past 10).
        var idSet = roster.Select(npc => npc.Id ?? string.Empty).ToHashSet(StringComparer.Ordinal);
        CheckEqual(PinnedRosterIds.Length, idSet.Count, "roster: id set size 10 (ids unique)");
        foreach (string pinned in PinnedRosterIds)
        {
            Check(idSet.Contains(pinned), $"roster: pinned id '{pinned}' present");
        }

        // §7.1's castle pin, stated explicitly (the set equality above
        // already covers it — the pin is worth naming).
        foreach (string castleId in new[] { "castle_ruler", "castle_warden", "castle_sage" })
        {
            Check(idSet.Contains(castleId), $"§7.1: castle id '{castleId}' pinned");
        }

        // ---- (3) the D6 shape on every profile ----
        foreach (NpcProfile npc in roster)
        {
            string label = $"roster '{npc.Id ?? "(no id)"}'";
            Check(!string.IsNullOrWhiteSpace(npc.Id), $"{label}: Id non-empty (D6 shape)");
            Check(!string.IsNullOrWhiteSpace(npc.Name), $"{label}: Name non-empty");
            Check(!string.IsNullOrWhiteSpace(npc.Role), $"{label}: Role non-empty (D6 shape)");
            Check(!string.IsNullOrWhiteSpace(npc.ToneHint), $"{label}: ToneHint non-empty (D6 shape)");
            Check(!string.IsNullOrWhiteSpace(npc.Persona), $"{label}: Persona non-empty");
            Check(!string.IsNullOrWhiteSpace(npc.ThinkingFlavor), $"{label}: ThinkingFlavor non-empty");
            Check(npc.CannedLines.Count >= 2, $"{label}: ≥2 canned lines");
            for (int i = 0; i < npc.CannedLines.Count; i++)
            {
                Check(!string.IsNullOrWhiteSpace(npc.CannedLines[i]), $"{label}: canned line {i} non-empty");
            }
        }

        // ---- (4) malformed temp file → throws naming the path ----
        string root = NewTempRoot();
        try
        {
            Directory.CreateDirectory(root);
            string malformed = Path.Combine(root, "npcs-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(malformed, "{ not json at all");

            string? caught = null;
            try
            {
                NpcRoster.Load(malformed);
            }
            catch (Exception ex)
            {
                caught = ex.Message;
            }

            Check(caught is not null && caught.Contains(malformed, StringComparison.Ordinal),
                "malformed: Load throws naming the path");
        }
        finally
        {
            CleanupTempRoot(root);
        }

        // ---- (5) duplicate ids → throws (the loader names the id) ----
        string dupRoot = NewTempRoot();
        try
        {
            Directory.CreateDirectory(dupRoot);
            string dupFile = Path.Combine(dupRoot, "npcs-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(dupFile, """
                [
                  { "id": "dupe", "name": "A", "role": "r", "location": "l", "tone_hint": "t",
                    "persona": "p", "canned_lines": ["x"], "thinking_flavor": "f" },
                  { "id": "dupe", "name": "B", "role": "r", "location": "l", "tone_hint": "t",
                    "persona": "p", "canned_lines": ["y"], "thinking_flavor": "g" }
                ]
                """);

            string? caught = null;
            try
            {
                NpcRoster.Load(dupFile);
            }
            catch (Exception ex)
            {
                caught = ex.Message;
            }

            Check(caught is not null && caught.Contains("dupe", StringComparison.Ordinal),
                "duplicate: Load throws naming the duplicate id");
        }
        finally
        {
            CleanupTempRoot(dupRoot);
        }
    }

    // ==================================================================
    // Section: action-engine (T2.6)
    //
    // RaonActionEngine's §13.7 chain over a SyntheticBackend test double
    // (scripted chunk outputs — the harness's "recorded Raon outputs", D14;
    // no model, no window), against a REAL ValidationContext from the
    // seeded-campaign fixture (the ContextCaps pattern):
    //   (1) valid array → Accepted, no repair (one call; the caller's turn
    //       passes through; the §13.3 prompt heads the history, the rolling
    //       record follows; multi-chunk output buffers into the array);
    //   (2) invalid array → ONE repair retry (the second request carries
    //       the §13.7 RepairPrompt + seed+1, same session + player text) →
    //       second valid → Accepted with Repaired == true;
    //   (3) invalid twice → UsedCannedFallback + the NPC's canned line
    //       (CannedLines[0] — the pinned deterministic selection); the
    //       null-seed path bumps options.Seed +1;
    //   (4) parse failure twice → fallback with the parse error surfaced;
    //   (5) backend exception → canned fallback (session still disposed);
    //   (6) empty reply → canned fallback (no repair — nothing to repair);
    //   (7) mixed first array → repair → the sound rest accepted
    //       (Repaired, D1's per-action rule);
    //   (8) the empty action array [] → Accepted (zero actions — the
    //       executor's D1 decision is the CALLER's), no repair;
    //   (9) the empty-CannedLines guard → the generic line.
    // Plus the lifecycle pins: one fresh session per turn (D4), disposed in
    // finally; the backend itself is never disposed by the engine; the
    // caller's rolling record is never mutated.
    // ==================================================================

    /// <summary>
    /// Sync wrapper over the async section body — the console harness has
    /// no SynchronizationContext and the scripted backend completes
    /// synchronously, so the wait cannot deadlock.
    /// </summary>
    private static void ActionEngine() => ActionEngineAsync().GetAwaiter().GetResult();

    private static async Task ActionEngineAsync()
    {
        // The seeded fixture (the ContextCaps pattern) — a REAL
        // ValidationContext (D13): world + inventory + arc read back from
        // the temp-root save.
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                FixtureCampaignName, FixturePremise, FixtureSeed, repo, null));
            var validation = new ValidationContext(
                repo.ReadWorld(summary.Id), repo.ReadInventory(summary.Id), repo.ReadArc(summary.Id));

            // The shared request inputs: the real §13.3 render, a synthetic
            // §13.4 context block (the engine treats it opaquely), a 2-turn
            // rolling record (§13.5).
            var npc = new NpcProfile(
                "Synthetic Sage",
                "You are a synthetic test NPC for the action-engine golden section.",
                ["The sage murmurs an answer.", "The sage waves you off without a word."],
                Id: "synthetic_sage",
                Role: "Sage",
                ToneHint: "measured and dry",
                ThinkingFlavor: "The sage's eyes drift to the map…");
            string systemPrompt = PromptTemplates.DialogSystemPrompt(npc);
            const string userContext =
                "<world day=\"1\" time=\"morning\" />\n<player topic=\"greet\">Any word on the crypt?</player>";
            var rolling = new List<ChatTurn>
            {
                new(ChatRole.User, "Hello?"),
                new(ChatRole.Assistant, "The night is quiet, traveler."),
            };

            // The scripted replies (D14's "recorded Raon outputs" — answer
            // text only; the reasoning is stripped upstream, §13.1). The
            // invalid give_item trips the SEMANTIC unknown-item check; the
            // malformed document trips the PARSE check (unknown
            // discriminator → JsonException, .NET 10 — the T1.2 NB).
            const string validDialog =
                """
                [{"type":"display_dialog","text":"Cold air rises from those stairs, traveler.","mood":"grim"}]
                """;
            const string invalidGive =
                """
                [{"type":"give_item","item_id":"not_a_real_item","qty":1}]
                """;
            const string goldGive =
                """
                [{"type":"give_item","item_id":"gold","qty":5}]
                """;
            const string validSetFlag =
                """
                [{"type":"set_flag","flag":"crypt_probe","value":true}]
                """;
            const string malformed =
                """
                [{"type":"not_a_type"}]
                """;
            const string mixed =
                """
                [{"type":"display_dialog","text":"Aye, the crypts stir at night.","mood":"grim"},{"type":"give_item","item_id":"not_a_real_item","qty":1}]
                """;
            const string unknownItemRepairPrompt =
                "Your last reply was invalid: unknown item 'not_a_real_item'. Reply with the JSON array only.";

            var explicitTurn = new RaonTurnOptions(200, 777);
            var defaultTurn = new RaonTurnOptions(null, null);

            // ---- (1) valid array → Accepted, no repair ----
            {
                (RaonActionReply reply, SyntheticBackend backend, List<string> logs) =
                    await RunTurnAsync(validation, npc, systemPrompt, userContext, rolling,
                        explicitTurn, ScriptedReply.FromChunks("[", validDialog[1..^1], "]"));

                Check(!reply.UsedCannedFallback, "valid: no fallback");
                Check(!reply.Repaired, "valid: no repair");
                Check(reply.Errors is null, "valid: Errors null (accepted)");
                Check(reply.FallbackText is null, "valid: FallbackText null");
                CheckEqual(1, reply.Actions.Count, "valid: one action");
                Check(reply.Actions[0] is DisplayDialogAction { Mood: ActionMood.Grim } dialog
                    && dialog.Text == "Cold air rises from those stairs, traveler.",
                    "valid: the dialog action parses (multi-chunk buffering)");
                CheckEqual(validDialog, reply.RawText, "valid: RawText = the received text");
                CheckEqual(1, backend.Calls.Count, "valid: exactly ONE backend call (no repair)");
                RecordedCall call = backend.Calls[0];
                CheckEqual(explicitTurn, call.Turn!, "valid: the caller's turn passes through verbatim");
                CheckEqual(userContext, call.PlayerText, "valid: the §13.4 context is the player text");
                CheckEqual(3, call.History.Count, "valid: history = system + rolling record");
                CheckEqual(new ChatTurn(ChatRole.System, systemPrompt), call.History[0],
                    "valid: the §13.3 prompt heads the history");
                CheckEqual(rolling[0], call.History[1], "valid: the rolling record follows");
                CheckEqual(rolling[1], call.History[2], "valid: the rolling record follows");
                CheckEqual(1, backend.Sessions.Count, "valid: one fresh session per turn (D4)");
                Check(ReferenceEquals(backend.Sessions[0], call.Session), "valid: the call carries the session");
                CheckEqual(npc.Name, backend.Sessions[0].NpcId, "valid: the session names the NPC");
                CheckEqual(1, backend.Sessions[0].DisposeCount, "valid: the session is disposed (finally)");
                Check(!backend.Disposed, "valid: the engine never disposes the backend");
                Check(rolling.Count == 2
                    && rolling[0] == new ChatTurn(ChatRole.User, "Hello?")
                    && rolling[1] == new ChatTurn(ChatRole.Assistant, "The night is quiet, traveler."),
                    "valid: the caller's rolling record is never mutated");
                Check(!logs.Any(line => line.Contains("repair", StringComparison.Ordinal)
                    || line.Contains("fallback", StringComparison.Ordinal)),
                    "valid: no repair/fallback event logged");
            }

            // ---- (2) invalid array → ONE repair retry → valid → Accepted,
            //      Repaired == true ----
            {
                (RaonActionReply reply, SyntheticBackend backend, List<string> logs) =
                    await RunTurnAsync(validation, npc, systemPrompt, userContext, rolling,
                        explicitTurn,
                        ScriptedReply.FromChunks(invalidGive),
                        ScriptedReply.FromChunks(goldGive));

                Check(reply.Repaired, "repair: Repaired == true");
                Check(!reply.UsedCannedFallback, "repair: no fallback");
                Check(reply.Errors is null, "repair: Errors null (accepted)");
                Check(reply.FallbackText is null, "repair: FallbackText null");
                CheckEqual(1, reply.Actions.Count, "repair: one action");
                Check(reply.Actions[0] is GiveItemAction { ItemId: "gold", Qty: 5 },
                    "repair: the REPAIR reply's actions execute (the first reply is discarded whole)");
                CheckEqual(goldGive, reply.RawText, "repair: RawText = the LAST raw text received");
                CheckEqual(2, backend.Calls.Count, "repair: exactly TWO backend calls");
                RecordedCall first = backend.Calls[0];
                RecordedCall second = backend.Calls[1];
                CheckEqual(explicitTurn, first.Turn!, "repair: the first call carries the caller's turn");
                CheckEqual(new RaonTurnOptions(200, 778), second.Turn!,
                    "repair: the retry preserves MaxTokens, bumps the seed +1 (777 → 778)");
                CheckEqual(userContext, second.PlayerText, "repair: the retry re-sends the SAME player text");
                CheckEqual(4, second.History.Count, "repair: the retry history = first history + the repair prompt");
                CheckEqual(new ChatTurn(ChatRole.User, unknownItemRepairPrompt), second.History[3],
                    "repair: the last history turn is the §13.7 RepairPrompt");
                CheckEqual(3, first.History.Count, "repair: the first call has no repair prompt");
                Check(ReferenceEquals(first.Session, second.Session), "repair: one turn = one session (D4)");
                CheckEqual(1, backend.Sessions.Count, "repair: one fresh session per turn (D4)");
                CheckEqual(1, backend.Sessions[0].DisposeCount, "repair: the session is disposed (finally)");
                Check(logs.Any(line => line.Contains("repair retry", StringComparison.Ordinal)
                    && line.Contains("777 → 778", StringComparison.Ordinal)),
                    "repair: the §18 repair-attempted event logs the seed bump");
                Check(logs.Any(line => line.Contains("repair accepted", StringComparison.Ordinal)),
                    "repair: the §18 repair-result event logs acceptance");
            }

            // ---- (3) invalid twice → canned fallback (the null-seed path
            //      bumps options.Seed +1) ----
            {
                (RaonActionReply reply, SyntheticBackend backend, List<string> logs) =
                    await RunTurnAsync(validation, npc, systemPrompt, userContext, rolling,
                        defaultTurn,
                        ScriptedReply.FromChunks(invalidGive),
                        ScriptedReply.FromChunks(invalidGive));

                Check(reply.UsedCannedFallback, "invalid-twice: canned fallback");
                Check(!reply.Repaired, "invalid-twice: Repaired false (the repair result was not accepted)");
                CheckEqual(0, reply.Actions.Count, "invalid-twice: no actions execute");
                CheckEqual(npc.CannedLines[0], reply.FallbackText,
                    "invalid-twice: FallbackText = CannedLines[0] (the pinned deterministic selection)");
                Check(reply.Errors is { Count: 1 }
                    && reply.Errors[0].Code == "semantic"
                    && reply.Errors[0].Message.Contains("not_a_real_item", StringComparison.Ordinal),
                    "invalid-twice: the FINAL attempt's errors surface (semantic unknown-item)");
                CheckEqual(invalidGive, reply.RawText, "invalid-twice: RawText = the last raw text received");
                CheckEqual(2, backend.Calls.Count, "invalid-twice: two calls (first + repair)");
                CheckEqual(new RaonTurnOptions(null, 1235), backend.Calls[1].Turn!,
                    "invalid-twice: the null seed falls back to options.Seed (1234) + 1");
                Check(logs.Any(line => line.Contains("repair retry", StringComparison.Ordinal)),
                    "invalid-twice: the repair was attempted");
                Check(logs.Any(line => line.Contains("canned fallback", StringComparison.Ordinal)),
                    "invalid-twice: the fallback event logs");
            }

            // ---- (4) parse failure twice → fallback, the parse error
            //      surfaces ----
            {
                (RaonActionReply reply, SyntheticBackend backend, List<string> logs) =
                    await RunTurnAsync(validation, npc, systemPrompt, userContext, rolling,
                        defaultTurn,
                        ScriptedReply.FromChunks(malformed),
                        ScriptedReply.FromChunks(malformed));

                Check(reply.UsedCannedFallback, "parse-twice: canned fallback");
                Check(reply.Errors is { Count: 1 }
                    && reply.Errors[0].Code == "parse"
                    && reply.Errors[0].ActionIndex == -1,
                    "parse-twice: the document-level parse error surfaces (ActionIndex -1)");
                ChatTurn retryPrompt = backend.Calls[1].History[^1];
                Check(retryPrompt.Role == ChatRole.User
                    && retryPrompt.Content.StartsWith(
                        "Your last reply was invalid: the reply could not be parsed as an action array:",
                        StringComparison.Ordinal),
                    "parse-twice: the retry carries the parse RepairPrompt");
                Check(logs.Any(line => line.Contains("parse", StringComparison.Ordinal)),
                    "parse-twice: the §18 event logs the parse failure");
            }

            // ---- (5) backend exception → canned fallback ----
            {
                (RaonActionReply reply, SyntheticBackend backend, List<string> logs) =
                    await RunTurnAsync(validation, npc, systemPrompt, userContext, rolling,
                        defaultTurn,
                        ScriptedReply.Throwing(new HttpRequestException("synthetic recorded output failed")));

                Check(reply.UsedCannedFallback, "exception: canned fallback");
                Check(!reply.Repaired, "exception: no repair");
                CheckEqual(0, reply.Actions.Count, "exception: no actions execute");
                CheckEqual(npc.CannedLines[0], reply.FallbackText, "exception: the canned line serves");
                Check(reply.Errors is null, "exception: Errors null (no validation ran)");
                Check(reply.RawText is null, "exception: RawText null (no chunks received)");
                CheckEqual(1, backend.Calls.Count, "exception: one call (the failure is terminal — no repair)");
                CheckEqual(1, backend.Sessions[0].DisposeCount, "exception: the session is disposed even on failure");
                Check(!backend.Disposed, "exception: the engine never disposes the backend");
                Check(logs.Any(line => line.Contains("HttpRequestException", StringComparison.Ordinal)
                    && line.Contains("canned fallback", StringComparison.Ordinal)),
                    "exception: the §18 event logs the failure + the fallback");
            }

            // ---- (6) empty reply → canned fallback (no repair — nothing
            //      to repair; the unclosed-think shape strips to zero
            //      chunks) ----
            {
                (RaonActionReply reply, SyntheticBackend backend, List<string> logs) =
                    await RunTurnAsync(validation, npc, systemPrompt, userContext, rolling,
                        defaultTurn,
                        ScriptedReply.FromChunks());

                Check(reply.UsedCannedFallback, "empty: canned fallback");
                Check(reply.Errors is null, "empty: Errors null (no validation ran)");
                Check(reply.RawText is null, "empty: RawText null (no chunks received)");
                CheckEqual(npc.CannedLines[0], reply.FallbackText, "empty: the canned line serves");
                CheckEqual(1, backend.Calls.Count, "empty: one call (no repair retry)");
                Check(logs.Any(line => line.Contains("empty reply", StringComparison.Ordinal)),
                    "empty: the §18 event logs the empty reply");
            }

            // ---- (7) mixed first array → repair → the sound rest accepted
            //      (D1's per-action rule — but the repair reply REPLACES the
            //      first reply whole) ----
            {
                (RaonActionReply reply, SyntheticBackend backend, List<string> logs) =
                    await RunTurnAsync(validation, npc, systemPrompt, userContext, rolling,
                        defaultTurn,
                        ScriptedReply.FromChunks(mixed),
                        ScriptedReply.FromChunks(validSetFlag));

                Check(reply.Repaired, "mixed: Repaired == true (the repair was accepted)");
                Check(!reply.UsedCannedFallback, "mixed: no fallback");
                Check(reply.Errors is null, "mixed: Errors null (accepted)");
                CheckEqual(2, backend.Calls.Count, "mixed: two calls (the mixed array triggers the repair)");
                CheckEqual(new ChatTurn(ChatRole.User, unknownItemRepairPrompt), backend.Calls[1].History[^1],
                    "mixed: the retry carries the RepairPrompt built from the mixed array's first error");
                CheckEqual(1, reply.Actions.Count, "mixed: one action");
                Check(reply.Actions[0] is SetFlagAction { Flag: "crypt_probe", Value.Bool: true },
                    "mixed: the REPAIR reply's sound actions execute");
                CheckEqual(validSetFlag, reply.RawText, "mixed: RawText = the repair reply's text");
                Check(logs.Any(line => line.Contains("repair retry", StringComparison.Ordinal)),
                    "mixed: the repair was attempted");
            }

            // ---- (8) the empty action array [] → Accepted (zero actions —
            //      the executor's D1 decision is the CALLER's), no repair ----
            {
                (RaonActionReply reply, SyntheticBackend backend, List<string> logs) =
                    await RunTurnAsync(validation, npc, systemPrompt, userContext, rolling,
                        defaultTurn,
                        ScriptedReply.FromChunks("[]"));

                Check(!reply.UsedCannedFallback, "empty-array: no fallback");
                Check(!reply.Repaired, "empty-array: no repair ([] validates Accepted)");
                CheckEqual(0, reply.Actions.Count, "empty-array: zero actions (the caller's D1 decision)");
                Check(reply.Errors is null, "empty-array: Errors null");
                CheckEqual("[]", reply.RawText, "empty-array: RawText = the received text");
                CheckEqual(1, backend.Calls.Count, "empty-array: one call (no repair)");
                Check(!logs.Any(line => line.Contains("repair", StringComparison.Ordinal)),
                    "empty-array: no repair logged");
            }

            // ---- (9) the empty-CannedLines guard → the generic line ----
            {
                var silent = new NpcProfile("Silent One", "You are a silent test NPC.");
                (RaonActionReply reply, SyntheticBackend backend, List<string> logs) =
                    await RunTurnAsync(validation, silent, PromptTemplates.DialogSystemPrompt(silent),
                        userContext, rolling, defaultTurn, ScriptedReply.FromChunks());

                Check(reply.UsedCannedFallback, "empty-canned: canned fallback");
                CheckEqual("Silent One seems lost in thought and says nothing.", reply.FallbackText,
                    "empty-canned: the generic line (the RaonDialogueEngine precedent)");
                CheckEqual(1, backend.Sessions[0].DisposeCount, "empty-canned: the session is disposed");
                Check(logs.Any(line => line.Contains("canned fallback", StringComparison.Ordinal)),
                    "empty-canned: the fallback event logs");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// Runs ONE engine turn over a FRESH SyntheticBackend: enqueues the
    /// scripted replies, drives RequestAsync with the shared request
    /// inputs, and returns the reply + the backend's recorded calls + the
    /// log lines (the case assertions read these). The engine + backend +
    /// log sink are per-turn (the engine is stateless; D4).
    /// </summary>
    private static async Task<(RaonActionReply Reply, SyntheticBackend Backend, List<string> Logs)> RunTurnAsync(
        ValidationContext validation,
        NpcProfile npc,
        string systemPrompt,
        string userContext,
        List<ChatTurn> rolling,
        RaonTurnOptions turn,
        params ScriptedReply[] script)
    {
        var logs = new List<string>();
        var backend = new SyntheticBackend();
        foreach (ScriptedReply scripted in script)
        {
            backend.Enqueue(scripted);
        }

        var engine = new RaonActionEngine(backend, new RaonOptions { Log = message => logs.Add(message) });
        RaonActionReply reply = await engine.RequestAsync(npc, systemPrompt, userContext, rolling, validation, turn);
        return (reply, backend, logs);
    }

    // ==================================================================
    // Section: request-async (T2.7)
    //
    // RaonDialogueEngine.RequestAsync's growth (§17/T2.7) over the
    // SyntheticBackend test double (T2.6's doubles, reused — D14's
    // "recorded Raon outputs"), against a REAL ValidationContext + a real
    // §13.4 context from the seeded-campaign fixture (the ContextCaps/
    // action-engine pattern), through the engine's backend-injection seam
    // (the T2.7 ctor overload — StartAsync adopts the injected backend,
    // Dispose never disposes it):
    //   (1) valid turn → Accepted, no repair; the persistence hook fires
    //       EXACTLY ONCE with the appended pair (Who "player" + the
    //       registry key, the SetDialogContext day, QuestId null for a
    //       non-quest topic); the recorded call: history = system(§13.3) +
    //       the rolling turns, playerText = the built §13.4 XML,
    //       Turn.MaxTokens == 512 (M8 unified cap — D12's 256-dialog
    //       ceiling superseded; every topic carries it);
    //   (2) quest topics (ask_quest + request_work) →
    //       Turn.MaxTokens == 512 (the same unified cap); the persisted turns carry the fixture's
    //       focused quest id (§13.5's excerpt store accumulates);
    //   (3) invalid → the repair path through the engine → Repaired, the
    //       hook fires once with the REPAIR reply's dialog text;
    //   (4) invalid twice → UsedCannedFallback, the hook does NOT fire,
    //       nothing persists (a follow-up turn's history proves it);
    //   (5) canned mode (backend null): RequestAsync serves the profile's
    //       canned line (cursor rotation — the AskAsync precedent), no
    //       persistence, no hook;
    //   (6) Chronicler + Epilogue → NotSupportedException naming M6 (D8);
    //   (7) registry keying (D5): a profile WITH Id keys on Id (AskAsync +
    //       RequestAsync); a 3-arg profile keys on Name (the smoke's
    //       shape); AskAsync's record never leaks into the dialog store
    //       (the P5 dual-store coexistence);
    //   (8) LoadDialog(null) → fresh; a seeded file's Rolling feeds the
    //       request history; the default day (1) without SetDialogContext;
    //       an unregistered key loads lazily (registration still gates
    //       requests); SetDialogContext's day bound;
    //   (9) the M4 T4.2 seam: a quest-topic turn whose reply emits
    //       add_quest + complete_quest is accepted and still tags its
    //       exchange (§13.5); the tagged excerpt round-trips through
    //       WriteDialog/ReadDialog and feeds <recent_dialog> on the next
    //       turn; a ready_to_turn_in focus quest (§11.3 step 4) still tags
    //       (the M4 T4.2 focus extension).
    // ==================================================================

    /// <summary>
    /// Sync wrapper over the async section body — the console harness has
    /// no SynchronizationContext and the scripted backend completes
    /// synchronously, so the wait cannot deadlock (the action-engine
    /// precedent).
    /// </summary>
    private static void RequestAsync() => RequestAsyncSectionAsync().GetAwaiter().GetResult();

    private static async Task RequestAsyncSectionAsync()
    {
        // The seeded fixture (the ContextCaps/action-engine pattern) — REAL
        // records for the §13.4 context + the ValidationContext (D13).
        string root = NewTempRoot();
        try
        {
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                FixtureCampaignName, FixturePremise, FixtureSeed, repo, null));

            CampaignMeta meta = repo.ReadCampaignMeta(summary.Id);
            PartyFile party = repo.ReadParty(summary.Id);
            InventoryFile inventory = repo.ReadInventory(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);
            StoryArcFile arc = repo.ReadArc(summary.Id);

            // The fixture's focused quest (D7/D10): quest 0 is the ONLY
            // visible active quest — the engine's focus rule (the FIRST
            // visible active, world order — ContextBuilder's D7 rule) must
            // pick it for the quest-tagging assertions.
            QuestEntry focus = world.Quests.First(q => q.Visible && q.Status == "active");
            CheckEqual(arc.Quests[0].Id, focus.Id, "fixture: the focused quest pairs with arc quest 0");

            ValidationContext validation = new(world, inventory, arc);

            // The shared NPC (the T2.6 shape — a roster-style profile WITH
            // an Id: the registry key is the Id, D5).
            var npc = new NpcProfile(
                "Synthetic Sage",
                "You are a synthetic test NPC for the request-async golden section.",
                ["The sage murmurs an answer.", "The sage waves you off without a word."],
                Id: "synthetic_sage",
                Role: "Sage",
                ToneHint: "measured and dry",
                ThinkingFlavor: "The sage's eyes drift to the map…");
            const string npcKey = "synthetic_sage";
            string systemPrompt = PromptTemplates.DialogSystemPrompt(npc);

            // The scripted replies (the T2.6 corpus — answer text only; the
            // invalid give_item trips the SEMANTIC unknown-item check).
            const string validDialog =
                """
                [{"type":"display_dialog","text":"Cold air rises from those stairs, traveler.","mood":"grim"}]
                """;
            const string invalidGive =
                """
                [{"type":"give_item","item_id":"not_a_real_item","qty":1}]
                """;
            const string repairDialog =
                """
                [{"type":"display_dialog","text":"Aye, the crypts stir at night. Bring a torch.","mood":"grim"}]
                """;
            const string repairText = "Aye, the crypts stir at night. Bring a torch.";

            // The shared §13.4 context input (greet topic — M8's unified
            // 512 cap; REAL records → a REAL context XML).
            var context = new DialogContextInput(
                meta, party, inventory, world, arc, [],
                "greet", "Any word on the crypt?", null, null);
            const string playerText = "Any word on the crypt?";

            // ---- (1) valid turn via the engine over SyntheticBackend ----
            {
                var logs = new List<string>();
                var backend = new SyntheticBackend();
                backend.Enqueue(ScriptedReply.FromChunks(validDialog));

                var saves = new List<DialogFile>();
                var engine = new RaonDialogueEngine(
                    new RaonOptions { BackendMode = RaonBackendMode.CannedOnly, Log = message => logs.Add(message) },
                    backend);
                engine.RegisterNpc(npc);
                engine.SetDialogContext(7, file => saves.Add(file));
                await engine.StartAsync();

                RaonActionReply reply = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, context, playerText, validation);

                Check(!reply.UsedCannedFallback, "valid: no fallback");
                Check(!reply.Repaired, "valid: no repair");
                Check(reply.Errors is null && reply.FallbackText is null, "valid: no error/fallback payload");
                CheckEqual(1, reply.Actions.Count, "valid: one action");
                Check(reply.Actions[0] is DisplayDialogAction { Mood: ActionMood.Grim } dialog
                    && dialog.Text == "Cold air rises from those stairs, traveler.",
                    "valid: the dialog action parses through the engine");

                // The recorded call: history = system(§13.3) + the rolling
                // turns (fresh store → system alone); playerText = the built
                // §13.4 XML; the D12 dialog cap.
                CheckEqual(1, backend.Calls.Count, "valid: exactly ONE backend call (no repair)");
                RecordedCall call = backend.Calls[0];
                CheckEqual(new RaonTurnOptions(512, null), call.Turn!,
                    "valid: the dialog cap (512, M8 unified — the seed stays null)");
                CheckEqual(ContextBuilder.Build(context), call.PlayerText,
                    "valid: playerText = the built §13.4 XML");
                CheckEqual(1, call.History.Count, "valid: history = system alone (fresh dialog store)");
                CheckEqual(new ChatTurn(ChatRole.System, systemPrompt), call.History[0],
                    "valid: the §13.3 prompt heads the history");

                // The persistence hook fires EXACTLY ONCE with the appended pair.
                CheckEqual(1, saves.Count, "valid: the save hook fires exactly once");
                DialogFile saved = saves[0];
                CheckEqual(DialogFile.CurrentVersion, saved.Version, "valid: Version from the fresh seed");
                CheckEqual(npcKey, saved.NpcId, "valid: NpcId = the registry key");
                CheckEqual(2, saved.Rolling.Count, "valid: the appended pair");
                CheckEqual(new DialogTurn("player", playerText, 7), saved.Rolling[0],
                    "valid: the player turn (Who 'player', the SetDialogContext day, unscoped)");
                CheckEqual(new DialogTurn(npcKey, "Cold air rises from those stairs, traveler.", 7), saved.Rolling[1],
                    "valid: the npc turn (Who = the registry key)");
                Check(saved.Rolling[0].QuestId is null && saved.Rolling[1].QuestId is null,
                    "valid: QuestId null (a non-quest topic)");
                CheckEqual(0, saved.QuestExcerpts.Count, "valid: no excerpts (unscoped turns)");
                Check(logs.Any(line => line.Contains("dialog persisted", StringComparison.Ordinal)),
                    "valid: the §18 persistence event logs");

                // The engine never disposes the injected backend (the seam's
                // ownership contract — Dispose leaves it untouched).
                Check(!backend.Disposed, "valid: the engine never disposes the backend");
                engine.Dispose();
                Check(!backend.Disposed, "valid: Dispose never disposes the injected backend");
            }

            // ---- (2) quest topics (D12's set: ask_quest + request_work)
            //      → the 512 cap + the tagged turns (§13.5's store 2) ----
            {
                var backend = new SyntheticBackend();
                backend.Enqueue(ScriptedReply.FromChunks(validDialog));
                backend.Enqueue(ScriptedReply.FromChunks(validDialog));

                var saves = new List<DialogFile>();
                using var engine = new RaonDialogueEngine(
                    new RaonOptions { BackendMode = RaonBackendMode.CannedOnly }, backend);
                engine.RegisterNpc(npc);
                engine.SetDialogContext(3, file => saves.Add(file));
                await engine.StartAsync();

                var questContext = context with { TopicId = "ask_quest", FreeText = "What do you know about the crypt?" };
                RaonActionReply reply = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, questContext, "What do you know about the crypt?", validation);

                Check(!reply.UsedCannedFallback && !reply.Repaired, "quest: accepted, no repair");
                CheckEqual(1, backend.Calls.Count, "quest: one backend call");
                CheckEqual(new RaonTurnOptions(512, null), backend.Calls[0].Turn!,
                    "quest: the quest-heavy cap (512, D12)");
                Check(backend.Calls[0].PlayerText.Contains("<quest_focus>", StringComparison.Ordinal),
                    "quest: the context carries the quest_focus block");

                CheckEqual(1, saves.Count, "quest: the save hook fires once");
                DialogFile saved = saves[0];
                CheckEqual(focus.Id, saved.Rolling[0].QuestId!,
                    "quest: the player turn carries the focused quest id (§13.5's tagging)");
                CheckEqual(focus.Id, saved.Rolling[1].QuestId!,
                    "quest: the npc turn carries the focused quest id");
                CheckEqual(1, saved.QuestExcerpts.Count, "quest: ONE excerpt (§13.5's store 2)");
                CheckEqual(focus.Id, saved.QuestExcerpts[0].QuestId,
                    "quest: the excerpt is keyed by the focused quest");
                CheckEqual(2, saved.QuestExcerpts[0].Turns.Count,
                    "quest: both turns land in the excerpt");

                // request_work — the OTHER quest-heavy topic — raises the cap
                // too, and the excerpt ACCUMULATES (under the per-quest cap).
                var workContext = context with { TopicId = "request_work", FreeText = "Any work for me?" };
                RaonActionReply second = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, workContext, "Any work for me?", validation);

                Check(!second.UsedCannedFallback, "quest: request_work accepted");
                CheckEqual(new RaonTurnOptions(512, null), backend.Calls[1].Turn!,
                    "quest: request_work also raises the cap (512 — D12's full set)");
                CheckEqual(2, saves.Count, "quest: the hook fired twice (two successful turns)");
                CheckEqual(4, saves[1].Rolling.Count, "quest: turn 2 appends onto turn 1's record");
                CheckEqual(4, saves[1].QuestExcerpts[0].Turns.Count,
                    "quest: the excerpt accumulates (the rolling cap does not bite: 4 < MaxHistoryTurns·2)");
            }

            // ---- (3) invalid → the repair path through the engine ----
            {
                var logs = new List<string>();
                var backend = new SyntheticBackend();
                backend.Enqueue(ScriptedReply.FromChunks(invalidGive));
                backend.Enqueue(ScriptedReply.FromChunks(repairDialog));

                var saves = new List<DialogFile>();
                using var engine = new RaonDialogueEngine(
                    new RaonOptions { BackendMode = RaonBackendMode.CannedOnly, Log = message => logs.Add(message) },
                    backend);
                engine.RegisterNpc(npc);
                engine.SetDialogContext(4, file => saves.Add(file));
                await engine.StartAsync();

                RaonActionReply reply = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, context, "Give me something.", validation);

                Check(reply.Repaired, "repair: Repaired == true (through the engine)");
                Check(!reply.UsedCannedFallback, "repair: no fallback");
                CheckEqual(2, backend.Calls.Count, "repair: two backend calls (first + repair)");
                CheckEqual(new RaonTurnOptions(512, 1235), backend.Calls[1].Turn!,
                    "repair: the retry preserves the 512 cap, bumps the seed +1 (options.Seed 1234 → 1235)");
                CheckEqual("Give me something.", saves[0].Rolling[0].Text,
                    "repair: the player turn is the request text");
                CheckEqual(repairText, saves[0].Rolling[1].Text,
                    "repair: the npc turn is the REPAIR reply's text (the first reply is discarded whole)");
                Check(logs.Any(line => line.Contains("repair accepted", StringComparison.Ordinal)),
                    "repair: the §18 repair-result event logs");
            }

            // ---- (4) invalid twice → the canned fallback; NOTHING persists
            //      (the hook never fires; a follow-up turn proves it) ----
            {
                var logs = new List<string>();
                var backend = new SyntheticBackend();
                backend.Enqueue(ScriptedReply.FromChunks(invalidGive));
                backend.Enqueue(ScriptedReply.FromChunks(invalidGive));
                backend.Enqueue(ScriptedReply.FromChunks(validDialog));

                var saves = new List<DialogFile>();
                using var engine = new RaonDialogueEngine(
                    new RaonOptions { BackendMode = RaonBackendMode.CannedOnly, Log = message => logs.Add(message) },
                    backend);
                engine.RegisterNpc(npc);
                engine.SetDialogContext(5, file => saves.Add(file));
                await engine.StartAsync();

                RaonActionReply reply = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, context, playerText, validation);

                Check(reply.UsedCannedFallback, "fallback: canned");
                Check(!reply.Repaired, "fallback: no repair accepted");
                CheckEqual(0, reply.Actions.Count, "fallback: no actions");
                CheckEqual(npc.CannedLines[0], reply.FallbackText,
                    "fallback: RaonActionEngine's pinned CannedLines[0] selection");
                CheckEqual(0, saves.Count, "fallback: the hook does NOT fire");
                Check(logs.Any(line => line.Contains("canned fallback", StringComparison.Ordinal)),
                    "fallback: the §18 fallback event logs");

                // The failed turn persisted NOTHING — the next (successful)
                // turn's history proves it: system alone, no appended pair.
                RaonActionReply second = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, context, "One more word?", validation);
                Check(!second.UsedCannedFallback, "fallback: the next turn succeeds");
                CheckEqual(3, backend.Calls.Count, "fallback: 2 (the fallback turn) + 1 (the next turn)");
                CheckEqual(1, backend.Calls[2].History.Count,
                    "fallback: the failed turn persisted nothing — the next history is system-only");
                CheckEqual(1, saves.Count, "fallback: the hook fired once — on the SUCCESSFUL turn only");
                CheckEqual(2, saves[0].Rolling.Count, "fallback: the successful turn's pair only");
            }

            // ---- (5) canned mode (backend null): the profile's canned line
            //      serves (cursor rotation); no persistence, no hook ----
            {
                var saves = new List<DialogFile>();
                using var engine = new RaonDialogueEngine(new RaonOptions
                {
                    BackendMode = RaonBackendMode.CannedOnly,
                });
                engine.RegisterNpc(npc);
                engine.SetDialogContext(6, file => saves.Add(file));
                await engine.StartAsync();

                Check(!engine.IsModelActive, "canned: no model active");

                RaonActionReply first = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, context, playerText, validation);
                Check(first.UsedCannedFallback && !first.Repaired, "canned: fallback reply shape");
                CheckEqual(0, first.Actions.Count, "canned: no actions");
                Check(first.RawText is null && first.Errors is null, "canned: no raw/error payload");
                CheckEqual(npc.CannedLines[0], first.FallbackText, "canned: the FIRST line (cursor 0)");

                RaonActionReply second = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, context, "Anything else?", validation);
                CheckEqual(npc.CannedLines[1], second.FallbackText,
                    "canned: the cursor ROTATES (the AskAsync precedent)");

                RaonActionReply third = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, context, "Last word?", validation);
                CheckEqual(npc.CannedLines[0], third.FallbackText, "canned: the cursor wraps");

                CheckEqual(0, saves.Count, "canned: no persistence, no hook");
            }

            // ---- (6) non-Dialog modes → NotSupportedException naming M6
            //      (D8) ----
            {
                using var engine = new RaonDialogueEngine(new RaonOptions
                {
                    BackendMode = RaonBackendMode.CannedOnly,
                });
                engine.RegisterNpc(npc);
                await engine.StartAsync();

                foreach (RaonMode mode in new[] { RaonMode.Chronicler, RaonMode.Epilogue })
                {
                    string? caught = null;
                    try
                    {
                        await engine.RequestAsync(mode, npcKey, context, playerText, validation);
                    }
                    catch (NotSupportedException ex)
                    {
                        caught = ex.Message;
                    }

                    Check(caught is not null
                        && caught.Contains("M6", StringComparison.Ordinal)
                        && caught.Contains(mode.ToString(), StringComparison.Ordinal),
                        $"mode {mode}: NotSupportedException names M6 + the mode");
                }
            }

            // ---- (7) registry keying (D5): Id ?? Name ----
            {
                // (a) a profile WITH Id: the registry key is the Id —
                //     AskAsync AND RequestAsync look up by it; the Name is
                //     NOT a key. AskAsync's record never leaks into the
                //     dialog store (the P5 dual-store coexistence).
                var backend = new SyntheticBackend();
                backend.Enqueue(ScriptedReply.FromChunks("The sage answers without lifting his eyes."));
                backend.Enqueue(ScriptedReply.FromChunks(validDialog));

                var engine = new RaonDialogueEngine(
                    new RaonOptions { BackendMode = RaonBackendMode.CannedOnly }, backend);
                engine.RegisterNpc(npc);
                await engine.StartAsync();

                // AskAsync by the Id (the model path — the scripted reply streams through).
                var asked = new StringBuilder();
                await foreach (string chunk in engine.AskAsync(npcKey, "Hello?"))
                {
                    asked.Append(chunk);
                }
                CheckEqual("The sage answers without lifting his eyes.", asked.ToString(),
                    "keying: AskAsync finds the Id-keyed NPC");

                // RequestAsync by the Id — the request history is system-only
                // (AskAsync's record lives in the SEPARATE legacy store).
                RaonActionReply reply = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, context, playerText, validation);
                Check(!reply.UsedCannedFallback, "keying: RequestAsync finds the Id-keyed NPC");
                CheckEqual(1, backend.Calls[1].History.Count,
                    "keying: AskAsync's record never leaks into the dialog store (the request history is system-only)");

                // The Name is NOT a registry key — both paths throw.
                string? caught = null;
                try
                {
                    await engine.RequestAsync(RaonMode.Dialog, npc.Name, context, playerText, validation);
                }
                catch (KeyNotFoundException ex)
                {
                    caught = ex.Message;
                }
                Check(caught is not null && caught.Contains(npc.Name, StringComparison.Ordinal),
                    "keying: the Name is NOT a registry key (RequestAsync)");

                caught = null;
                try
                {
                    await foreach (string chunk in engine.AskAsync(npc.Name, "Hello?"))
                    {
                        _ = chunk;
                    }
                }
                catch (KeyNotFoundException)
                {
                    caught = "thrown";
                }
                Check(caught is not null, "keying: the Name is NOT a registry key (AskAsync)");

                engine.Dispose();
                Check(!backend.Disposed, "keying: the injected backend survives the engine's disposal");
            }
            {
                // (b) the 3-arg scaffold shape (Id null): the key is the
                //     Name — the smoke's shape; the canned cursor is shared
                //     across AskAsync + RequestAsync (rotation).
                var legacy = new NpcProfile("Old Maren", "You are a weathered blacksmith.",
                    ["Maren sets down the hammer.", "Maren nods slowly."]);

                using var engine = new RaonDialogueEngine(new RaonOptions
                {
                    BackendMode = RaonBackendMode.CannedOnly,
                });
                engine.RegisterNpc(legacy);
                await engine.StartAsync();

                var asked = new StringBuilder();
                await foreach (string chunk in engine.AskAsync("Old Maren", "Hello?"))
                {
                    asked.Append(chunk);
                }
                CheckEqual("Maren sets down the hammer.", asked.ToString(),
                    "keying: the 3-arg profile keys on Name (AskAsync — the smoke's shape)");

                RaonActionReply reply = await engine.RequestAsync(
                    RaonMode.Dialog, "Old Maren", context, playerText, validation);
                CheckEqual("Maren nods slowly.", reply.FallbackText,
                    "keying: the canned cursor is shared across both paths (rotation)");
            }

            // ---- (8) LoadDialog + the day defaults ----
            {
                // (a) LoadDialog(null) → a FRESH file: the pair persists
                //     alone (the fresh seed's Version/NpcId).
                var backend = new SyntheticBackend();
                backend.Enqueue(ScriptedReply.FromChunks(validDialog));
                var saves = new List<DialogFile>();
                using var engine = new RaonDialogueEngine(
                    new RaonOptions { BackendMode = RaonBackendMode.CannedOnly }, backend);
                engine.RegisterNpc(npc);
                engine.LoadDialog(npcKey, null);
                engine.SetDialogContext(9, file => saves.Add(file));
                await engine.StartAsync();

                RaonActionReply reply = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, context, playerText, validation);
                Check(!reply.UsedCannedFallback, "fresh load: accepted");
                CheckEqual(1, backend.Calls[0].History.Count,
                    "fresh load: the request history is system-only (the fresh store)");
                CheckEqual(1, saves.Count, "fresh load: the hook fires once");
                CheckEqual(DialogFile.CurrentVersion, saves[0].Version, "fresh load: Version from the fresh seed");
                CheckEqual(npcKey, saves[0].NpcId, "fresh load: NpcId = the registry key");
                CheckEqual(2, saves[0].Rolling.Count, "fresh load: the pair alone (no prior turns)");
            }
            {
                // (b) a seeded file's Rolling feeds the request history
                //     (the recorded call's history).
                var backend = new SyntheticBackend();
                backend.Enqueue(ScriptedReply.FromChunks(validDialog));
                using var engine = new RaonDialogueEngine(
                    new RaonOptions { BackendMode = RaonBackendMode.CannedOnly }, backend);
                engine.RegisterNpc(npc);
                var seeded = new DialogFile(DialogFile.CurrentVersion, npcKey,
                    [
                        new DialogTurn("player", "Hello?", 1),
                        new DialogTurn(npcKey, "The night is quiet, traveler.", 1),
                    ],
                    []);
                engine.LoadDialog(npcKey, seeded);
                await engine.StartAsync();

                RaonActionReply reply = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, context, playerText, validation);
                Check(!reply.UsedCannedFallback, "seeded load: accepted");
                RecordedCall call = backend.Calls[0];
                CheckEqual(3, call.History.Count, "seeded load: history = system + the 2 rolling turns");
                CheckEqual(new ChatTurn(ChatRole.User, "Hello?"), call.History[1],
                    "seeded load: the seeded player turn maps to User");
                CheckEqual(new ChatTurn(ChatRole.Assistant, "The night is quiet, traveler."), call.History[2],
                    "seeded load: the seeded npc turn maps to Assistant");
            }
            {
                // (c) the DEFAULT day (1) when SetDialogContext was never
                //     called — turn 1 appends under it (no hook yet); the
                //     delegate set LATER observes it in the saved file.
                var backend = new SyntheticBackend();
                backend.Enqueue(ScriptedReply.FromChunks(validDialog));
                backend.Enqueue(ScriptedReply.FromChunks(validDialog));
                var saves = new List<DialogFile>();
                using var engine = new RaonDialogueEngine(
                    new RaonOptions { BackendMode = RaonBackendMode.CannedOnly }, backend);
                engine.RegisterNpc(npc);
                await engine.StartAsync();

                await engine.RequestAsync(RaonMode.Dialog, npcKey, context, "First word.", validation);
                engine.SetDialogContext(5, file => saves.Add(file));
                await engine.RequestAsync(RaonMode.Dialog, npcKey, context, "Second word.", validation);

                CheckEqual(1, saves.Count, "default day: the hook fires on the second turn");
                CheckEqual(4, saves[0].Rolling.Count, "default day: both pairs persist");
                CheckEqual(1, saves[0].Rolling[0].Day, "default day: turn 1 stamped day 1 (the default)");
                CheckEqual(1, saves[0].Rolling[1].Day, "default day: turn 1's npc turn too");
                CheckEqual(5, saves[0].Rolling[2].Day, "default day: turn 2 stamped the set day (5)");
            }
            {
                // (d) LoadDialog accepts ANY key lazily (registration is NOT
                //     required) — the request still demands registration;
                //     SetDialogContext's day bound throws on < 1.
                using var engine = new RaonDialogueEngine(new RaonOptions
                {
                    BackendMode = RaonBackendMode.CannedOnly,
                });
                await engine.StartAsync();
                engine.LoadDialog("unregistered_npc", null); // no throw — lazy accept

                string? caught = null;
                try
                {
                    await engine.RequestAsync(RaonMode.Dialog, "unregistered_npc", context, playerText, validation);
                }
                catch (KeyNotFoundException)
                {
                    caught = "thrown";
                }
                Check(caught is not null,
                    "lazy load: an unregistered key still needs registration for the request");

                caught = null;
                try
                {
                    engine.SetDialogContext(0, null);
                }
                catch (ArgumentOutOfRangeException)
                {
                    caught = "thrown";
                }
                Check(caught is not null, "SetDialogContext: day < 1 throws (the documented bound)");
            }

            // ---- (9) M4 T4.2 seam: a quest-topic turn emitting add_quest +
            //      complete_quest still tags its exchanges (a), and the
            //      tagged excerpt round-trips through WriteDialog/ReadDialog
            //      and feeds <recent_dialog> on the next turn (b) ----
            {
                string focusId = focus.Id;

                // The §13.2 complete_quest precondition: the focused quest is
                // active with every declared flag fired (the fixture world is
                // fresh — flip its flags into a working copy for the turn).
                var firedFlags = new List<string>(world.Flags);
                foreach (FlagDecl decl in arc.Quests[0].Flags)
                {
                    if (!firedFlags.Contains(decl.Name, StringComparer.Ordinal))
                    {
                        firedFlags.Add(decl.Name);
                    }
                }

                WorldState firedWorld = world with { Flags = firedFlags };

                // A reply that emits BOTH quest actions beside the dialog
                // (the §11.3 step 4 shape: complete the focused quest + add
                // the next quest inline). Prefix is $ so the JSON braces stay
                // literal and {{focusId}} interpolates.
                string questActionReply = $$"""
                    [
                      { "type": "display_dialog", "text": "The ward is quiet at last — the next ruin calls you.", "mood": "grim" },
                      { "type": "add_quest", "quest": {
                          "title": "The Seam Reliquary",
                          "description": "Recover the reliquary from the freshly carved crypt wing.",
                          "dungeon": "new",
                          "new_dungeon": { "theme_id": "crypt", "floors": 2 },
                          "flags": [
                            { "name": "seam_reliquary_chest", "purpose": "chest", "detail": "dead-end chest, floor 2" }
                          ],
                          "reward": { "gold": 25, "items": [] },
                          "boss_id": null
                      } },
                      { "type": "complete_quest", "quest_id": "{{focusId}}" }
                    ]
                    """;

                var backend = new SyntheticBackend();
                backend.Enqueue(ScriptedReply.FromChunks(questActionReply));
                var saves = new List<DialogFile>();
                using var engine = new RaonDialogueEngine(
                    new RaonOptions { BackendMode = RaonBackendMode.CannedOnly }, backend);
                engine.RegisterNpc(npc);
                engine.SetDialogContext(11, file => saves.Add(file));
                await engine.StartAsync();

                var firedValidation = new ValidationContext(firedWorld, inventory, arc);
                var questTopicContext = new DialogContextInput(
                    meta, party, inventory, firedWorld, arc, [],
                    "request_work", "Any work for me?", null, null);
                RaonActionReply seamReply = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, questTopicContext, "Any work for me?", firedValidation);

                Check(!seamReply.UsedCannedFallback, "seam: the quest-action reply is accepted (no fallback)");
                Check(!seamReply.Repaired, "seam: the quest-action reply is accepted without repair");
                CheckEqual(3, seamReply.Actions.Count,
                    "seam: display_dialog + add_quest + complete_quest all parsed");
                CheckEqual(new RaonTurnOptions(512, null), backend.Calls[0].Turn!,
                    "seam: the quest-heavy cap (512, D12)");
                Check(backend.Calls[0].PlayerText.Contains("<quest_focus>", StringComparison.Ordinal),
                    "seam: the context carries <quest_focus> for the focused quest");
                CheckEqual(1, saves.Count, "seam: the save hook fires once (a successful turn)");
                DialogFile savedSeam = saves[0];
                CheckEqual(2, savedSeam.Rolling.Count, "seam: the exchange pair persisted");
                CheckEqual(focusId, savedSeam.Rolling[0].QuestId!,
                    "seam: the player turn is tagged with the focused quest (add_quest/complete_quest did not disturb the tagging path)");
                CheckEqual(focusId, savedSeam.Rolling[1].QuestId!,
                    "seam: the npc turn is tagged with the focused quest");
                CheckEqual(1, savedSeam.QuestExcerpts.Count, "seam: one quest-scoped excerpt (§13.5 store 2)");
                CheckEqual(focusId, savedSeam.QuestExcerpts[0].QuestId,
                    "seam: the excerpt is keyed by the focused quest");
                CheckEqual(2, savedSeam.QuestExcerpts[0].Turns.Count, "seam: both turns land in the excerpt");

                // (b) round-trip through the store; the read-back excerpt is
                // the next turn's RecentQuestDialog feed → <recent_dialog>.
                repo.WriteDialog(summary.Id, savedSeam);
                DialogFile? seamRead = repo.ReadDialog(summary.Id, npcKey);
                Check(seamRead is not null, "seam: the tagged dialog file round-trips through WriteDialog/ReadDialog");
                CheckEqual(1, seamRead!.QuestExcerpts.Count, "seam: the excerpt survives the store round-trip");
                CheckEqual(focusId, seamRead.QuestExcerpts[0].QuestId,
                    "seam: the quest id survives the store round-trip");
                CheckEqual(focusId, seamRead.QuestExcerpts[0].Turns[0].QuestId!,
                    "seam: the player turn's tag survives the round-trip");
                CheckEqual(focusId, seamRead.QuestExcerpts[0].Turns[1].QuestId!,
                    "seam: the npc turn's tag survives the round-trip");

                var nextTurnContext = new DialogContextInput(
                    meta, party, inventory, firedWorld, arc, seamRead.QuestExcerpts[0].Turns,
                    "ask_quest", "What do you know about the crypt?", null, null);
                string nextContext = ContextBuilder.Build(nextTurnContext);
                Check(nextContext.Contains("<recent_dialog>"),
                    "seam: the round-tripped excerpt feeds <recent_dialog> on the next turn");
                Check(nextContext.Contains("The ward is quiet at last"),
                    "seam: the persisted npc line renders in <recent_dialog>");
                Check(nextContext.Contains("Any work for me?"),
                    "seam: the persisted player line renders in <recent_dialog>");

                // The §11.3 step 4 state (quest 0 promoted to ready_to_turn_in
                // by EvaluateQuests): the engine's tagging focus rule (M4 T4.2
                // extension) still tags a quest-topic turn with quest 0 — the
                // M3 "active"-only rule would leave QuestId null here.
                WorldState readyWorld = QuestOps.EvaluateQuests(arc, firedWorld);
                CheckEqual("ready_to_turn_in", readyWorld.Quests[0].Status,
                    "seam: EvaluateQuests promotes quest 0 to ready_to_turn_in");
                backend.Enqueue(ScriptedReply.FromChunks(validDialog));
                var readyContext = new DialogContextInput(
                    meta, party, inventory, readyWorld, arc, [],
                    "ask_quest", "What do you know about the crypt?", null, null);
                RaonActionReply readyReply = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, readyContext, "What do you know about the crypt?",
                    new ValidationContext(readyWorld, inventory, arc));
                Check(!readyReply.UsedCannedFallback, "seam: the ready_to_turn_in turn is accepted");
                CheckEqual(2, saves.Count, "seam: the save hook fires again on the ready_to_turn_in turn");
                DialogFile readySaved = saves[1];
                CheckEqual(focusId, readySaved.Rolling[^2].QuestId!,
                    "seam: a ready_to_turn_in focus quest still tags the player turn (M4 T4.2 focus extension)");
                CheckEqual(focusId, readySaved.Rolling[^1].QuestId!,
                    "seam: a ready_to_turn_in focus quest still tags the npc turn");
                CheckEqual(4, readySaved.QuestExcerpts[0].Turns.Count,
                    "seam: the ready_to_turn_in turn appends to the same quest excerpt");
            }

            // ---- (10) §13.1 per-turn seed (DeriveTurnSeed): campaign seed
            //      + persisted turn index, repair retry bumps +1 (D3), and
            //      the §13.1 shared sampling constants ----
            {
                var backend = new SyntheticBackend();
                backend.Enqueue(ScriptedReply.FromChunks(validDialog));
                backend.Enqueue(ScriptedReply.FromChunks(invalidGive));
                backend.Enqueue(ScriptedReply.FromChunks(repairDialog));
                using var engine = new RaonDialogueEngine(
                    new RaonOptions { BackendMode = RaonBackendMode.CannedOnly, DeriveTurnSeed = true }, backend);
                engine.RegisterNpc(npc);
                await engine.StartAsync();

                RaonActionReply first = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, context, playerText, validation);
                Check(!first.UsedCannedFallback, "seed: first turn accepted");
                CheckEqual(new RaonTurnOptions(512, (uint)(meta.Seed & 0x7FFF_FFFF)), backend.Calls[0].Turn!,
                    "seed: turn 1 = campaign seed + 0 (persisted rolling count 0)");

                RaonActionReply second = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, context, "Give me something.", validation);
                Check(second.Repaired, "seed: second turn repaired");
                uint derived = (uint)((meta.Seed + 2) & 0x7FFF_FFFF);
                CheckEqual(new RaonTurnOptions(512, derived), backend.Calls[1].Turn!,
                    "seed: turn 2 = campaign seed + 2 (one persisted exchange = 2 stored turns)");
                CheckEqual(new RaonTurnOptions(512, derived + 1), backend.Calls[2].Turn!,
                    "seed: repair retry bumps the derived seed +1 (D3)");

                var sampling = new RaonOptions();
                CheckEqual(1.5f, sampling.PresencePenalty, "sampling: presence penalty 1.5 (§13.1)");
                CheckEqual(0.95f, sampling.TopP, "sampling: top-p 0.95 (§13.1)");
                CheckEqual(0.05f, sampling.MinP, "sampling: min-p 0.05 (§13.1)");
            }

            // ---- (11) §18's context-budget alert (M7 T3.2): the engine
            //      logs a line when the BUILT context estimate exceeds the
            //      ~600-token dialog budget — never a crash, the turn still
            //      completes (the canned fallback stays available). Small
            //      context (the fixture — under budget) → NO alert; the
            //      oversized quest state (40 long-named flags — §13.4's cap
            //      bounds the ROW count, not the name lengths, so the flags
            //      block grows past the budget) → alert + accepted turn. ----
            {
                var backend = new SyntheticBackend();
                backend.Enqueue(ScriptedReply.FromChunks(validDialog));
                backend.Enqueue(ScriptedReply.FromChunks(validDialog));
                var budgetLogs = new List<string>();
                using var engine = new RaonDialogueEngine(
                    new RaonOptions
                    {
                        BackendMode = RaonBackendMode.CannedOnly,
                        Log = message => budgetLogs.Add(message),
                    }, backend);
                engine.RegisterNpc(npc);
                await engine.StartAsync();

                // The under-budget half: the fixture context's estimate sits
                // under the ~600 budget → no alert line, the turn is accepted.
                int smallEstimate = ContextBuilder.EstimateTokens(ContextBuilder.Build(context));
                Check(smallEstimate <= LiveContextBudget,
                    $"budget: the fixture context is under budget (≈{smallEstimate} ≤ {LiveContextBudget})");
                RaonActionReply smallReply = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, context, playerText, validation);
                Check(!smallReply.UsedCannedFallback, "budget: the under-budget turn is accepted");
                Check(!budgetLogs.Any(line => line.Contains("over the ~", StringComparison.Ordinal)),
                    "budget: no alert line for the under-budget context");

                // The oversized half: 40 flags with 60+ char names — the row
                // cap holds (the context-caps section pins it), the NAMES push
                // the estimate over the budget.
                var longFlags = new List<string>(ContextBuilder.MaxFlags);
                for (int i = 0; i < ContextBuilder.MaxFlags; i++)
                {
                    longFlags.Add(string.Concat($"long_flag_{i:00}_", new string('x', 48)));
                }
                WorldState overWorld = world with { Flags = longFlags };
                ValidationContext overValidation = new(overWorld, inventory, arc);
                DialogContextInput overContext = context with { World = overWorld };
                int overEstimate = ContextBuilder.EstimateTokens(ContextBuilder.Build(overContext));
                Check(overEstimate > LiveContextBudget,
                    $"budget: the oversized context exceeds it (≈{overEstimate} > {LiveContextBudget})");
                RaonActionReply overReply = await engine.RequestAsync(
                    RaonMode.Dialog, npcKey, overContext, playerText, overValidation);
                Check(budgetLogs.Any(line =>
                        line.Contains($"over the ~{LiveContextBudget}-token dialog budget", StringComparison.Ordinal)),
                    "budget: the over-cap alert fires (the §18 log line)");
                Check(budgetLogs.Any(line => line.Contains(npcKey, StringComparison.Ordinal)),
                    "budget: the alert names the NPC");
                Check(!overReply.UsedCannedFallback,
                    "budget: the turn still completes (the alert is a log line, not a crash)");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ==================================================================
    // Section: fallback-matrix (M7 T3.3)
    //
    // §13.1's backend chain + §13.1's warmup, HEADLESS (no model needed —
    // the card's cap/fallback matrices are synthetic): every BackendMode
    // over MISSING model/server paths (temp-root paths — deterministic on
    // ANY machine: the in-process model load and the sidecar's File.Exists
    // checks both fail fast) degrades to canned lines; the GPU dimension
    // (0 vs 99) is inert without a model (the failure precedes any device
    // use — the loop asserts both columns uniformly); and the warmup
    // contract (injected backend → ONE dummy call; canned → no-op;
    // not-started → throws).
    // ==================================================================

    private static void FallbackMatrix() => FallbackMatrixAsync().GetAwaiter().GetResult();

    private static async Task FallbackMatrixAsync()
    {
        string root = NewTempRoot();
        try
        {
            // The missing paths — under the temp root (never the real XDG
            // data dir), so the chain's failure is deterministic everywhere.
            string missingModel = Path.Combine(root, "no-such-model.gguf");
            string missingServer = Path.Combine(root, "no-such-server");

            // The chain's NPC (the request-async fixture shape — the canned
            // lines serve the degraded turns).
            var npc = new NpcProfile(
                "Chain Probe",
                "You are a synthetic NPC for the fallback-matrix section.",
                ["The chain degrades quietly.", "The probe waves you off without a word."],
                Id: "chain_probe");

            // ---- (1) the matrix: mode × GPU ∈ {0, 99} over missing paths
            //      → the canned terminal state, every combination ----
            foreach (RaonBackendMode mode in new[]
                     {
                         RaonBackendMode.Auto,
                         RaonBackendMode.InProcessOnly,
                         RaonBackendMode.SidecarOnly,
                         RaonBackendMode.CannedOnly,
                     })
            {
                foreach (int gpu in new[] { 0, 99 })
                {
                    var logs = new List<string>();
                    var options = new RaonOptions
                    {
                        BackendMode = mode,
                        ModelPath = missingModel,
                        SidecarServerPath = missingServer,
                        GpuLayerCount = gpu,
                        Log = message => logs.Add(message),
                    };
                    using var engine = new RaonDialogueEngine(options);
                    engine.RegisterNpc(npc);
                    await engine.StartAsync();

                    Check(!engine.IsModelActive,
                        $"chain {mode}/gpu{gpu}: no model active (missing paths)");
                    Check(engine.ActiveBackendName is null,
                        $"chain {mode}/gpu{gpu}: the canned terminal state (no backend)");

                    // The chain's terminal state keeps the game playable
                    // (§20's no-LLM gate): a canned turn still serves.
                    var served = new List<string>();
                    await foreach (string line in engine.AskAsync("chain_probe", "Hello?"))
                    {
                        served.Add(line);
                    }
                    Check(served.Count > 0, $"chain {mode}/gpu{gpu}: the canned turn serves");

                    // The mode's own log signature (the failure lines carry
                    // the exception's type/message — machine-dependent, so
                    // only the stable prefixes are pinned).
                    switch (mode)
                    {
                        case RaonBackendMode.CannedOnly:
                            Check(logs.Any(line => line.Contains("canned-lines mode (no model)", StringComparison.Ordinal)),
                                $"chain {mode}/gpu{gpu}: the canned-mode log line");
                            break;
                        case RaonBackendMode.InProcessOnly:
                            Check(logs.Any(line => line.Contains("in-process backend failed to initialize", StringComparison.Ordinal))
                                && logs.Any(line => line.Contains("in-process backend unavailable — canned-lines mode", StringComparison.Ordinal)),
                                $"chain {mode}/gpu{gpu}: the in-process failure + degrade lines");
                            break;
                        case RaonBackendMode.SidecarOnly:
                            Check(logs.Any(line => line.Contains("sidecar backend failed to initialize", StringComparison.Ordinal))
                                && logs.Any(line => line.Contains("sidecar backend unavailable — canned-lines mode", StringComparison.Ordinal)),
                                $"chain {mode}/gpu{gpu}: the sidecar failure + degrade lines");
                            break;
                        case RaonBackendMode.Auto:
                            // The full chain: in-process fails → sidecar
                            // fails → canned (the §13.1 degrade order).
                            Check(logs.Any(line => line.Contains("in-process backend failed to initialize", StringComparison.Ordinal))
                                && logs.Any(line => line.Contains("sidecar backend failed to initialize", StringComparison.Ordinal))
                                && logs.Any(line => line.Contains("all backends unavailable — canned-lines mode", StringComparison.Ordinal)),
                                $"chain {mode}/gpu{gpu}: the full degrade chain (in-process → sidecar → canned)");
                            break;
                    }
                }
            }

            // ---- (2) the warmup contract (M7 T3.3 / §13.1) ----

            // (a) An injected backend → ONE dummy call: the tiny cap, the
            //     System head, the fixed prompt; the completion log line; no
            //     dialog persistence side effects.
            {
                var backend = new SyntheticBackend();
                backend.Enqueue(ScriptedReply.FromChunks("OK"));
                var logs = new List<string>();
                using var engine = new RaonDialogueEngine(
                    new RaonOptions { Log = message => logs.Add(message) }, backend);
                await engine.StartAsync();
                await engine.WarmupAsync();

                CheckEqual(1, backend.Calls.Count, "warmup: exactly one dummy call");
                RecordedCall call = backend.Calls[0];
                Check(call.Turn is { MaxTokens: <= 64 },
                    "warmup: the dummy cap stays tiny (§13.1 warmup — cheap, not content)");
                Check(call.History.Count > 0 && call.History[0].Role == ChatRole.System,
                    "warmup: the dummy history carries the System head");
                Check(call.PlayerText.Length > 0,
                    "warmup: the dummy user message is non-empty");
                Check(logs.Any(line => line.Contains("warmup complete", StringComparison.Ordinal)),
                    "warmup: the completion log line");
                CheckEqual("warmup", backend.Sessions[0].NpcId,
                    "warmup: the synthetic warmup profile backs the session (never registered)");
            }

            // (b) The canned engine → no-op (no throw, the skip log).
            {
                var logs = new List<string>();
                using var engine = new RaonDialogueEngine(
                    new RaonOptions
                    {
                        BackendMode = RaonBackendMode.CannedOnly,
                        Log = message => logs.Add(message),
                    });
                await engine.StartAsync();
                await engine.WarmupAsync(); // must not throw
                Check(logs.Any(line => line.Contains("warmup skipped", StringComparison.Ordinal)),
                    "warmup: the canned no-op skip log");
            }

            // (c) Not started → throws, naming StartAsync (the
            //     RequestAsync precedent).
            {
                using var engine = new RaonDialogueEngine(new RaonOptions());
                string? caught = null;
                try
                {
                    await engine.WarmupAsync();
                }
                catch (InvalidOperationException ex)
                {
                    caught = ex.Message;
                }
                Check(caught is not null && caught.Contains("StartAsync", StringComparison.Ordinal),
                    "warmup: not-started throws, naming StartAsync");
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    // ==================================================================
    // Section: live-model (T2.8)
    //
    // The MODEL-GATED section (D14/R1): runs ONLY when the caller passed at
    // least one live-model arg explicitly (--gpu/--device/--model/--native/
    // --server/--mode — R1's opt-in); plain --actions prints the skip line
    // and counts ok (the card author's run). On opt-in, the production
    // engine path initializes the backend; when the backend fails or is
    // absent (StartAsync NEVER throws — the engine degrades to canned
    // lines), the section ALSO skips (R1 — never throws). When it runs:
    // ONE production RaonDialogueEngine (R4 — the engine owns its backend,
    // disposed at the end) over the REAL roster (NpcRoster.LoadDefault —
    // null → skip too) × the scripted §7 topic set (R5), grammar ON + the
    // game-path sampling (R3), through RequestAsync against the seeded-
    // campaign fixture's REAL context + ValidationContext (the established
    // pattern), measuring (§18/§20):
    //   - parse-success / validate-success / repair-usage rates + the
    //     INVALID-AFTER-REPAIR rate (the §20 gate — <5% = pass; a turn
    //     counts as invalid-after-repair when it ended in the canned
    //     fallback — §13.7's chain terminal state),
    //   - think-on checks (§18): no <think>/</think>/<| control text in
    //     the STORED history (read back through the temp repo after the
    //     run) NOR in the served lines (display texts + the fallback
    //     text) + loose per-reply char bounds (the caps INCLUDE the think
    //     block),
    //   - per-turn context size (EstimateTokens vs the ~600 budget —
    //     §18's alert; the engine logs its own over-budget line through
    //     the same sink) + elapsed ms (§18's latency budget — Vulkan
    //     ~1–2 s/action-mode expected).
    // The failure corpus (the raw invalid outputs — §18's prompt/grammar
    // tweak feed) dumps under a run dir whenever ANY turn ends invalid.
    //
    // MEASUREMENT BASIS (documented): RaonActionReply keeps the FINAL
    // state only (D3/D4) — parse-success counts turns whose FINAL attempt
    // parsed (accepted/repaired turns + fallbacks whose errors carry no
    // "parse" code); the first attempt's parse/validate split for
    // REPAIRED turns is not exposed by the contract — the repair-usage
    // count carries that signal.
    // ==================================================================

    // ---- live-model tunables (ONE block for the section — R3/R5/R7/R8) ----

    /// <summary>R3's game-path temperature — §13.1/D12: 0.2, slightly up
    /// from chat's 0.1 for wording variety; the measurement must PREDICT
    /// the game. RaonOptions' default is 0.1 (the session-1 chat baseline)
    /// — presence penalty 1.5 / top-p 0.95 / min-p 0.05 / seed 1234 are
    /// already RaonOptions' defaults, so only temperature is overridden.</summary>
    /// <summary>M8 story/dialogue depth — the game path's sampling temperature
    /// (RaonRuntimeConfig.GameTemperature, owner-tuned 0.2 → 0.4 → 0.6 for
    /// topic-aware conversational variety); the live section mirrors the game
    /// path.</summary>
    private const float LiveTemperature = 0.6f;

    /// <summary>R5's scripted topic set — the §7 conversation topics as the
    /// player's messages (D7: "the topic becomes the player's message to
    /// the LLM"); the same text feeds <see cref="DialogContextInput.FreeText"/>
    /// (the <c>&lt;player&gt;</c> block) AND the persisted player turn.
    /// Farewell is EXCLUDED (it closes a conversation, not a content probe).
    /// Budget: 5 topics × 10 roster NPCs = 50 turns × ~1–2 s (Vulkan
    /// action-mode) ≈ 1–2 min — the owner's patience budget.</summary>
    private static readonly (string TopicId, string PlayerText)[] LiveTopics =
    [
        ("greet", "Hello. Is this where I start my adventure?"),
        ("ask_dungeon_hint", "I heard something stirring in the old crypt below town. Tell me what you know."),
        ("ask_quest", "What work needs doing here? Tell me about the tasks on your mind."),
        ("request_work", "I can hold my own in a fight. What task can you give me?"),
        ("rumors", "What are people whispering about in town lately?"),
    ];

    /// <summary>R7's loose per-reply char bound — EVERY dialog turn's
    /// served line (M8 unified cap): the 512-token cap (§13.1/D12) INCLUDES
    /// the think block; observed dialog reasoning is tiny (9–17 chars —
    /// session1.md §10.4), but quest authoring may reason more, so the bound
    /// stays loose at ~6 chars/token × 512 (the smoke's 800-char bound is
    /// the 160-token precedent, scaled).</summary>
    private const int LiveReplyCharBound = 3200;

    /// <summary>The §18 dialog context budget — ContextBuilder.EstimateTokens'
    /// ~4-chars/token heuristic vs this; the section logs its own per-turn
    /// number (the engine logs its over-budget line through the same sink).</summary>
    private const int LiveContextBudget = 600;

    /// <summary>R8's corpus dir segment — under GetTempPath()/opencode (the
    /// NewTempRoot precedent; the suggested /tmp/opencode/m3-golden-corpus
    /// on this machine).</summary>
    private const string LiveCorpusDirName = "m3-golden-corpus";

    /// <summary>
    /// Sync wrapper over the async section body — the console harness has
    /// no SynchronizationContext, so the wait cannot deadlock (the
    /// action-engine/request-async precedent).
    /// </summary>
    private static void LiveModel(LiveConfig live) => LiveModelAsync(live).GetAwaiter().GetResult();

    private static async Task LiveModelAsync(LiveConfig live)
    {
        // R1's opt-in gate: plain --actions (no live arg passed explicitly)
        // skips the section — the card author's run.
        if (!live.OptIn)
        {
            Console.WriteLine("live-model: SKIPPED (no model)");
            return;
        }

        // R4: no roster → no run (skip, never throw — the same skip line).
        IReadOnlyList<NpcProfile>? roster = NpcRoster.LoadDefault();
        if (roster is null)
        {
            Console.WriteLine("live-model: SKIPPED (no model)");
            return;
        }

        // R6: the --npcs subset (validated in Program.cs — an unknown id
        // already exited 2); the subset's order is the run order.
        NpcProfile[] npcs = live.NpcIds is { Count: > 0 } subset
            ? subset.Select(id => roster.First(
                npc => string.Equals(npc.Id ?? npc.Name, id, StringComparison.Ordinal))).ToArray()
            : roster.ToArray();

        string root = NewTempRoot();
        try
        {
            // The seeded fixture (the ContextCaps/request-async pattern) —
            // REAL records for the §13.4 context + the ValidationContext.
            SaveRepository repo = new(root);
            CampaignSummary summary = new CampaignFactory().Create(new CampaignOptions(
                FixtureCampaignName, FixturePremise, FixtureSeed, repo, null));

            CampaignMeta meta = repo.ReadCampaignMeta(summary.Id);
            PartyFile party = repo.ReadParty(summary.Id);
            InventoryFile inventory = repo.ReadInventory(summary.Id);
            WorldState world = repo.ReadWorld(summary.Id);
            StoryArcFile arc = repo.ReadArc(summary.Id);

            // The fixture's focused quest (D7/D10): quest 0 is the ONLY
            // visible active quest (the request-async pattern).
            QuestEntry focus = world.Quests.First(q => q.Visible && q.Status == "active");

            // ask_dungeon_hint's focus (D13's note): the REAL crypt starter
            // id; FocusDungeonState stays null — the M3 live run is
            // spawn-grade (no <progress> block).
            string realDungeonId = world.Dungeons[0].Id;

            ValidationContext validation = new(world, inventory, arc);

            // R4: the production ctor (the engine owns the backend) + the
            // save closure — it writes through the temp-root repo (NEVER
            // the real XDG dir — the playtest-save-root rule) and tracks
            // the latest file per NPC (file.NpcId IS the registry key) for
            // the RecentQuestDialog feed (§13.5's loop — later quest-
            // focused turns read the excerpt back).
            var latest = new Dictionary<string, DialogFile>(StringComparer.Ordinal);
            var engineLogs = new List<string>();
            var options = new RaonOptions
            {
                ModelPath = live.ModelPath,
                NativeLibraryPath = File.Exists(live.NativeLibraryPath) ? live.NativeLibraryPath : null,
                SidecarServerPath = File.Exists(live.SidecarServerPath) ? live.SidecarServerPath : null,
                BackendMode = live.Mode,
                GpuLayerCount = live.GpuLayerCount,
                VulkanDeviceName = live.VulkanDeviceName,
                SidecarPort = live.SidecarPort,
                ReasoningBudget = live.ReasoningBudget, // T2.9: §20 think-block cap (sidecar-only)
                Temperature = LiveTemperature,       // R3's game-path sampling
                DeriveTurnSeed = true,               // §13.1 per-turn seed (game-path parity)
                Grammar = Path.GetFileName(live.ModelPath).Contains("gemma", StringComparison.OrdinalIgnoreCase)
                    ? ActionGrammar.DialogArrayNoThink
                    : ActionGrammar.DialogArray, // R3: grammar ON (no-think for Gemma)
                Log = message =>
                {
                    engineLogs.Add(message);
                    Console.WriteLine(message);
                },
            };
            Console.WriteLine(
                $"[live] sampling: temperature={options.Temperature} "
                + $"presence={options.PresencePenalty} top-p={options.TopP} min-p={options.MinP} "
                + $"| per-turn seed={(options.DeriveTurnSeed ? "on" : "off")}");
            int maxRollingTurns = Math.Max(1, options.MaxHistoryTurns) * 2;

            using var engine = new RaonDialogueEngine(options);
            foreach (NpcProfile npc in npcs)
            {
                engine.RegisterNpc(npc);
            }

            await engine.StartAsync();
            if (!engine.IsModelActive)
            {
                // R1: opt-in but the backend failed/was absent — the engine
                // degrades to canned lines (StartAsync never throws); skip.
                Console.WriteLine("live-model: SKIPPED (no model)");
                return;
            }

            Console.WriteLine(
                $"live-model: RUNNING — backend: {engine.ActiveBackendName} | "
                + $"{npcs.Length} NPC(s) × {LiveTopics.Length} topic(s) = {npcs.Length * LiveTopics.Length} turn(s)");

            // M7 T3.3 — §13.1's warmup (the game-path parity: the town host
            // warms up before the EngineReady flag flips): the dummy
            // generation absorbs the first-request pipeline cost BEFORE the
            // scripted turns, so turn 1 measures steady-state latency — the
            // card's "first-request post-warmup ≈ steady-state" check.
            var warmupSw = Stopwatch.StartNew();
            await engine.WarmupAsync();
            warmupSw.Stop();
            Console.WriteLine(
                $"[live] warmup: {warmupSw.ElapsedMilliseconds} ms (the dummy generation absorbed the first-request pipeline cost)");

            // The scene's pattern: day from the campaign meta.
            engine.SetDialogContext(meta.Day, file =>
            {
                latest[file.NpcId] = file;
                repo.WriteDialog(summary.Id, file);
            });

            int totalTurns = 0;
            int repairedTurns = 0;
            int fallbackTurns = 0;
            int parseFailTurns = 0;     // fallback: the final attempt failed to parse
            int noValidationTurns = 0;  // fallback: no text arrived at all (empty reply / backend failure)
            var corpus = new List<(string NpcKey, string TopicId, int TurnIndex, RaonActionReply Reply)>();

            foreach (NpcProfile npc in npcs)
            {
                string npcKey = npc.Id ?? npc.Name;

                // R4's documented choice: a FRESH dialog per NPC
                // (LoadDialog null — the D11 fresh seed): every NPC's
                // conversation is a standalone content probe; no
                // cross-NPC carryover.
                engine.LoadDialog(npcKey, null);
                int persistedTurns = 0; // the rolling count feeding the §13.1 per-turn seed

                for (int t = 0; t < LiveTopics.Length; t++)
                {
                    (string topicId, string playerText) = LiveTopics[t];
                    bool questTopic = topicId is "ask_quest" or "request_work"; // D12's quest-heavy set

                    // §13.5's loop (R4): the focused quest's excerpt turns
                    // from this NPC's latest saved file feed the quest
                    // topics' <recent_dialog> (Build takes the LAST 5 as
                    // is). greet/ask_dungeon_hint/rumors turns are unscoped
                    // (rolling only), so an NPC's first quest topic starts
                    // with an empty feed.
                    IReadOnlyList<DialogTurn> recentQuestDialog = [];
                    if (questTopic && latest.TryGetValue(npcKey, out DialogFile? saved))
                    {
                        recentQuestDialog = saved.QuestExcerpts
                            .FirstOrDefault(excerpt => excerpt.QuestId == focus.Id)?.Turns ?? [];
                    }

                    string? focusDungeonId = topicId == "ask_dungeon_hint" ? realDungeonId : null;
                    var context = new DialogContextInput(
                        meta, party, inventory, world, arc, recentQuestDialog,
                        topicId, playerText, focusDungeonId, null);

                    // §18's per-turn context-size log (the section's OWN
                    // number — the engine logs its over-budget line through
                    // the same sink). Build is pure/deterministic: the
                    // engine rebuilds the same string internally.
                    int estimate = ContextBuilder.EstimateTokens(ContextBuilder.Build(context));

                    // The per-turn sampling resolution (cap + §13.1 seed) the
                    // engine must choose for this topic, asserted against its
                    // own log line after the turn.
                    string label = $"live {npcKey}/{topicId}";
                    int expectedCap = 512; // M8 unified cap — every topic
                    uint expectedSeed = (uint)((meta.Seed + persistedTurns) & 0x7FFF_FFFF);
                    int logStart = engineLogs.Count;

                    var sw = Stopwatch.StartNew();
                    RaonActionReply reply = await engine.RequestAsync(
                        RaonMode.Dialog, npcKey, context, playerText, validation);
                    sw.Stop();
                    Check(engineLogs.Skip(logStart).Any(line =>
                        line.Contains($"cap {expectedCap}, seed {expectedSeed},", StringComparison.Ordinal)),
                        $"{label}: sampling resolved (cap {expectedCap}, seed {expectedSeed})");

                    totalTurns++;
                    if (reply.UsedCannedFallback)
                    {
                        // The §20 gate's unit: the turn ended in the canned
                        // fallback (§13.7's chain terminal state).
                        fallbackTurns++;
                        corpus.Add((npcKey, topicId, t, reply));
                        if (reply.Errors is null)
                        {
                            noValidationTurns++;
                        }
                        else if (reply.Errors.Any(error => error.Code == "parse"))
                        {
                            parseFailTurns++;
                        }
                    }
                    else if (reply.Repaired)
                    {
                        repairedTurns++;
                    }

                    // The served line (R7): the FIRST display text when
                    // accepted/repaired (the persistence hook's spoken-text
                    // rule), the canned line when fallback. Leak checks
                    // cover EVERY display text + the served line.
                    string served = reply.UsedCannedFallback
                        ? reply.FallbackText ?? string.Empty
                        : reply.Actions.OfType<DisplayDialogAction>()
                            .Select(display => display.Text)
                            .FirstOrDefault(text => !string.IsNullOrEmpty(text)) ?? string.Empty;

                    string outcome = reply.UsedCannedFallback
                        ? "INVALID-AFTER-REPAIR"
                        : reply.Repaired ? "repaired" : "ok";
                    int charBound = LiveReplyCharBound; // M8 unified cap — every topic
                    Console.WriteLine(
                        $"[live] {npcKey}/{topicId}: {sw.ElapsedMilliseconds} ms | "
                        + $"ctx ≈{estimate} tok (budget ~{LiveContextBudget}) | {outcome} | "
                        + $"served {served.Length} chars (bound {charBound})");

                    if (!reply.UsedCannedFallback
                        && reply.Actions.OfType<DisplayDialogAction>()
                            .Any(display => !string.IsNullOrWhiteSpace(display.Text)))
                    {
                        // PersistSuccessfulTurn appended the pair → the rolling
                        // count grows by 2 (trimmed at MaxHistoryTurns·2).
                        persistedTurns = Math.Min(maxRollingTurns, persistedTurns + 2);
                    }

                    Check(!ContainsThinkControls(served), $"{label}: served line carries no think/control text");
                    foreach (DisplayDialogAction display in reply.Actions.OfType<DisplayDialogAction>())
                    {
                        Check(!ContainsThinkControls(display.Text), $"{label}: display text carries no think/control text");
                    }

                    Check(served.Length <= charBound,
                        $"{label}: served line within the loose char bound ({served.Length} ≤ {charBound})");
                }
            }

            // ---- The headline rates (R7/R8 — §20's gate) ----
            double repairRate = totalTurns == 0 ? 0 : 100.0 * repairedTurns / totalTurns;
            double parseOkRate = totalTurns == 0 ? 0 : 100.0 * (totalTurns - parseFailTurns - noValidationTurns) / totalTurns;
            double validateOkRate = totalTurns == 0 ? 0 : 100.0 * (totalTurns - fallbackTurns) / totalTurns;
            double invalidRate = totalTurns == 0 ? 0 : 100.0 * fallbackTurns / totalTurns;

            Console.WriteLine();
            Console.WriteLine(
                $"[live] turns: {totalTurns} | parse-success: {parseOkRate:F1}% | "
                + $"validate-success: {validateOkRate:F1}% | repairs: {repairedTurns} ({repairRate:F1}%) | "
                + $"INVALID-AFTER-REPAIR: {invalidRate:F1}% (§20 gate: <5%)");

            if (fallbackTurns > 0)
            {
                Console.WriteLine(
                    $"[live] invalid-after-repair breakdown: parse-fail {parseFailTurns}, "
                    + $"validation-fail {fallbackTurns - parseFailTurns - noValidationTurns}, no-text {noValidationTurns}");

                // R8's corpus (§18's tweak feed): one file per invalid turn —
                // the raw output + the turn's npc/topic/turn-index + the
                // validator errors. Created LAZILY (only when failures
                // exist).
                string corpusDir = Path.Combine(
                    Path.GetTempPath(), "opencode", LiveCorpusDirName,
                    DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture));
                Directory.CreateDirectory(corpusDir);
                foreach ((string npcKey, string topicId, int turnIndex, RaonActionReply reply) in corpus)
                {
                    var sb = new StringBuilder();
                    sb.AppendLine($"npc: {npcKey}");
                    sb.AppendLine($"topic: {topicId}");
                    sb.AppendLine($"turn: {turnIndex}");
                    if (reply.Errors is null)
                    {
                        sb.AppendLine("errors: (none — no text arrived: empty reply or backend failure)");
                    }
                    else
                    {
                        foreach (ActionValidationError error in reply.Errors)
                        {
                            sb.AppendLine($"error: [{error.Code}] {error.Message} (action #{error.ActionIndex})");
                        }
                    }

                    sb.AppendLine("raw:");
                    sb.AppendLine(reply.RawText ?? "(no raw text — no attempt received any chunks)");
                    File.WriteAllText(Path.Combine(corpusDir, $"invalid-{npcKey}-{topicId}-{turnIndex}.txt"), sb.ToString());
                }

                Console.WriteLine($"[live] failure corpus: {corpusDir} ({fallbackTurns} file(s))");
            }

            if (invalidRate >= 5.0)
            {
                Fail("live-model §20 gate",
                    $"invalid-after-repair {invalidRate:F1}% — NOT under the 5% gate; "
                    + "the corpus above feeds a prompt/grammar tweak round (owner decision, §18)");
            }

            // The stored-history leak check (R7/§18): read every NPC's
            // dialog file BACK through the temp repo (the save closure
            // wrote it after every successful turn) and scan every stored
            // turn — rolling + excerpts — for think/control text
            // (ThinkStripper keeps reasoning out of the stored history).
            // An NPC with ZERO successful turns has no file (the hook
            // never fired) — skip.
            foreach (NpcProfile npc in npcs)
            {
                string npcKey = npc.Id ?? npc.Name;
                DialogFile? stored = repo.ReadDialog(summary.Id, npcKey);
                if (stored is null)
                {
                    continue;
                }

                foreach (DialogTurn turn in stored.Rolling)
                {
                    Check(!ContainsThinkControls(turn.Text),
                        $"{npcKey}: stored rolling turn ({turn.Who}) carries no think/control text");
                }

                foreach (QuestExcerpt excerpt in stored.QuestExcerpts)
                {
                    foreach (DialogTurn turn in excerpt.Turns)
                    {
                        Check(!ContainsThinkControls(turn.Text),
                            $"{npcKey}: stored excerpt turn ({turn.Who}) carries no think/control text");
                    }
                }
            }
        }
        finally
        {
            CleanupTempRoot(root);
        }
    }

    /// <summary>
    /// True when <paramref name="text"/> carries any think/control marker
    /// (§13.1 — reasoning never reaches stream/history; the smoke's marker
    /// set: <c>&lt;think&gt;</c>/<c>&lt;/think&gt;</c>/<c>&lt;|</c>).
    /// </summary>
    private static bool ContainsThinkControls(string text) =>
        text.Contains("<think>", StringComparison.Ordinal)
        || text.Contains("</think>", StringComparison.Ordinal)
        || text.Contains("<|", StringComparison.Ordinal);

    // ---- SyntheticBackend (T2.6's test double — D14's "recorded Raon
    // outputs" + synthetic edge cases) ----

    /// <summary>
    /// One scripted reply for the <see cref="SyntheticBackend"/>: either a
    /// chunk sequence (yielded in order — answer text only; the reasoning
    /// is stripped upstream per §13.1) or an exception (thrown when the
    /// reply is consumed — the backend-failure path). ZERO chunks = an
    /// empty reply (the unclosed-think shape strips to nothing).
    /// </summary>
    private sealed class ScriptedReply
    {
        private ScriptedReply(IReadOnlyList<string> chunks, Exception? error)
        {
            Chunks = chunks;
            Error = error;
        }

        public IReadOnlyList<string> Chunks { get; }
        public Exception? Error { get; }

        public static ScriptedReply FromChunks(params string[] chunks) => new(chunks, null);
        public static ScriptedReply Throwing(Exception error) => new([], error);
    }

    /// <summary>
    /// The harness's IRaonBackend test double: a queue of scripted replies
    /// consumed per ReplyAsync call (script exhaustion is a loud error —
    /// the engine must not make an unexpected extra reply request) + a
    /// record of every call (session, history snapshot, player text, turn)
    /// so the section can pin the repair shape. CreateSessionAsync hands
    /// out marker sessions that count their own disposals (the engine
    /// disposes in finally — D4); Dispose is flagged so the section can
    /// prove the engine never disposes the backend itself.
    /// </summary>
    private sealed class SyntheticBackend : IRaonBackend
    {
        private readonly Queue<ScriptedReply> _script = new();
        private readonly List<RecordedCall> _calls = [];
        private readonly List<SyntheticSession> _sessions = [];
        private bool _disposed;

        public string Name => "synthetic (recorded outputs)";

        public IReadOnlyList<RecordedCall> Calls => _calls;
        public IReadOnlyList<SyntheticSession> Sessions => _sessions;
        public bool Disposed => _disposed;

        public void Enqueue(ScriptedReply reply) => _script.Enqueue(reply);

        public Task InitializeAsync(RaonOptions options, CancellationToken cancellationToken = default)
            => Task.CompletedTask;

        public Task<IRaonSession> CreateSessionAsync(NpcProfile npc, CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentNullException.ThrowIfNull(npc);
            var session = new SyntheticSession(npc.Name);
            _sessions.Add(session);
            return Task.FromResult<IRaonSession>(session);
        }

        public async IAsyncEnumerable<string> ReplyAsync(
            IRaonSession session,
            IReadOnlyList<ChatTurn> history,
            string playerText,
            RaonTurnOptions? turn = null,
            [EnumeratorCancellation] CancellationToken cancellationToken = default)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentNullException.ThrowIfNull(session);

            // Record the call BEFORE consuming the script (an exhaustion
            // error still lands in the record — the section's call-count
            // assertions catch any unexpected extra request).
            _calls.Add(new RecordedCall(session, [.. history], playerText, turn));

            if (_script.Count == 0)
            {
                throw new InvalidOperationException(
                    "SyntheticBackend: the script is exhausted — the engine made an unexpected extra reply request.");
            }

            ScriptedReply reply = _script.Dequeue();
            if (reply.Error is not null)
            {
                throw reply.Error;
            }

            cancellationToken.ThrowIfCancellationRequested();
            foreach (string chunk in reply.Chunks)
            {
                yield return chunk;
            }
        }

        public void Dispose() => _disposed = true;
    }

    /// <summary>
    /// One recorded ReplyAsync call — the history is snapshotted (the
    /// engine must not mutate what it was given; the section asserts both
    /// sides).
    /// </summary>
    private sealed record RecordedCall(
        IRaonSession Session,
        IReadOnlyList<ChatTurn> History,
        string PlayerText,
        RaonTurnOptions? Turn);

    /// <summary>
    /// A marker session (the sidecar precedent): counts its own disposals
    /// so the section can pin the engine's finally-dispose (D4).
    /// </summary>
    private sealed class SyntheticSession : IRaonSession
    {
        public SyntheticSession(string npcId) => NpcId = npcId;

        public string NpcId { get; }
        public int DisposeCount { get; private set; }

        public void Dispose() => DisposeCount++;
    }
}

/// <summary>
/// The live-model section's configuration (T2.8/R9): everything the
/// <c>--actions</c> routing parsed from the live-model args, passed to
/// <see cref="ActionGoldens.Run"/>. <see cref="OptIn"/> is R1's gate —
/// true when the caller passed at least one live-model arg EXPLICITLY
/// (--gpu/--device/--model/--native/--server/--mode); the section runs
/// only on opt-in (plain <c>--actions</c> skips it).
/// </summary>
/// <param name="ModelPath">The GGUF path (--model; the XDG default otherwise).</param>
/// <param name="NativeLibraryPath">The libllama path (--native; the XDG default otherwise).</param>
/// <param name="SidecarServerPath">The llama-server path (--server; the XDG default otherwise).</param>
/// <param name="GpuLayerCount">Layers to offload (--gpu → 99; 0 = CPU).</param>
/// <param name="VulkanDeviceName">The pinned Vulkan device (--device; null = the default choice).</param>
/// <param name="Mode">The backend mode (--mode; Auto default — in-process first, sidecar fallback).</param>
/// <param name="SidecarPort">The sidecar loopback port (--port; 8123 default).</param>
/// <param name="ReasoningBudget">The sidecar reasoning budget in tokens (--reasoning-budget; caps the think block — §13.1 pins thinking ON, so a budget, NOT a disable); null = the server default (unrestricted).</param>
/// <param name="OptIn">R1's live-model opt-in — any live arg passed explicitly.</param>
/// <param name="NpcIds">The --npcs subset (validated in Program.cs — an unknown id exits 2); null = the full roster.</param>
public sealed record LiveConfig(
    string ModelPath,
    string? NativeLibraryPath,
    string? SidecarServerPath,
    int GpuLayerCount,
    string? VulkanDeviceName,
    RaonBackendMode Mode,
    int SidecarPort,
    int? ReasoningBudget,
    bool OptIn,
    IReadOnlyList<string>? NpcIds);