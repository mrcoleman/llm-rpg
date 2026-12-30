# M1 handoff — start of Phase 2 (party & save integration)

**Date:** 2026-12-21 · **Handed off after:** Phase 1 (T1.1–T1.5, character foundations) · **Commit:** `f3c5615`
**Plan:** `docs/plans/m1.md` (authoritative — §2 delegation rules, §4 decisions D1–D10, §5 API sketch + file map, §6 task cards T2.1–T2.3 + Appendix A excerpts).

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **24 suites, 0 failures**.
- Commits: `177ed2d` (plan) → `f3c5615` (phase 1: 12 files, +1824/−37). Working tree clean on `main` (this handoff doc committed on its own right after — see Deviations #6).
- Phase 1 shipped: **T1.1** item catalog reshaped to §15.2 (`ItemDef(Id, Name, Tier T1–T5, Type, ItemBonus? Bonus, Value)`; tiers remapped common→T1/uncommon→T2/rare→T3; 5 starter gear items) · **T1.2** class tree (20 classes, 28 data-only skills, class-change rules) · **T1.3** `Character` record (raw state only, D6; exact party.json keys pinned by tests) · **T1.4** progression formulas (race modifiers, attributes, derived stats, XP curve, GrantExp — one tunable constants block) · **T1.5** seeded `CharacterRoll.Roll` + `Rename`; `StartingRoster.BaseStats` now internal.
- Suite count 21 → 24 exactly as planned (new: `ClassTreeTests`, `CharacterModelTests`, `ProgressionTests`; appended: `CatalogTests`, `RosterTests`).

## Deviations from the plan (record)

1. **T1.4 — `Derive` consumes attribute mods only.** The card's example formulas (`Atk = Str·2 + Level`, …) have no equipment term, so `Derive` is a pure function of attributes + level; equipment raises combat parameters through its six attribute mods (training_sword +Str → +Atk, satisfying the "equipment raises Atk" check). `ItemBonus.Atk`/`ItemBonus.Def` are NOT consumed by M1 formulas — documented in the Progression.cs header as placeholders reserved for the combat design pass (D1/D7).
2. **T1.4 — `GrantExp` always returns a new record instance** (value-equal to the input at cap / zero amount), honoring the "returns a NEW Character" contract literally.
3. **T1.2 — flavor text:** branches/elites carry the §8.2 parenthetical verbatim; the 4 base classes + 7 elites without a parenthetical carry short placeholder flavor (noted in the ClassTree.cs header).
4. **T1.5 — defensive guards:** `ArgumentNullException.ThrowIfNull` on `Roll`'s rng / `Rename`'s character (matches `SeededRng.Pick` style); RosterTests got a private `ThrowsArgumentException` helper; the append added a `using` + `Run()` wiring (no unrelated reformatting).
5. **T1.1 — named-arg verbosity:** starter-gear `ItemBonus` instances write all 8 named args (records can't skip required positional parameters).
6. **Process — handoff committed immediately** (standalone `docs(handoff)` commit) instead of riding the next phase's commit. Plan §2.1 rule 4 was updated to match — safer for session pickup.

## New API surface (reference for T2.x prompts)

```csharp
// Classes/ClassTree.cs (T1.2)
public record ClassGrowth(int Str, int Vit, int Int, int Wis, int Agi, int Luc);   // per-level increments
public record SkillDef(string Id, string Name, int MinLevel, int TpCost);           // data-only (D5)
public record ClassDef(string Id, string Name, string Tier, string? ParentId, int MinLevel,
    ClassGrowth Base, ClassGrowth Growth, string Flavor, IReadOnlyList<SkillDef> Skills);
public static class ClassTree
{
    public static IReadOnlyList<ClassDef> All { get; }        // 20, declaration order base→branch→elite
    public static ClassDef ById(string id);                   // throws KeyNotFoundException
    public static bool CanChangeTo(string fromId, string toId, int level);  // parent + threshold; throws on unknown ids
    public static IReadOnlyList<ClassDef> BranchesOf(string baseId);        // empty list for unknown base
    public static ClassDef? EliteOf(string branchId);         // null for non-branch/unknown
}
// ids — base: fighter/mage/acolyte/rogue (Lv 1); branch (Lv 10): fencer/knight (fighter),
// runemaster/warlock (mage), cleric/inquisitor (acolyte), marksman/thief (rogue);
// elite (Lv 20): duelist_sovereign/paladin, archmage/grand_warlock, bishop/templar,
// sharpshooter/shadowmaster.

// Models/CharacterModels.cs (T1.3)
public record CharacterEquipment(string? Weapon, string? Shield, string? Head, string? Armor, string? Accessory);
public record CharacterResistances(int Slash, int Blunt, int Pierce, int Fire, int Ice, int Volt, int Holy, int Dark)
{ public static CharacterResistances None { get; } }
public record Character(string Id, string Name, string Race, string ClassId, int Level, long Exp,
    int Hp, int Tp, CharacterEquipment Equipment, CharacterResistances Resistances, string Duty, string Faith);
// party.json keys (PINNED by CharacterModelTests): id/name/race/class_id/level/exp/hp/tp/
// equipment/resistances/duty/faith · equipment: weapon/shield/head/armor/accessory ·
// resistances: slash/blunt/pierce/fire/ice/volt/holy/dark. NO attributes/derived fields (D6).

// Classes/Progression.cs (T1.4)
public record CharacterAttributes(int Str, int Vit, int Int, int Wis, int Agi, int Luc);
public record DerivedStats(int Atk, int Def, int MDef, int Hit, int Eva, int Crt, int MaxHp, int MaxTp);
public static class Progression
{
    public static ClassGrowth RaceModifiers(string race);    // human 0; elf Int+2/Agi+1; dwarf Vit+2; halfling Agi+2/Luc+1; unknown throws
    public static CharacterAttributes Attributes(Character c); // ClassDef.Base + Growth·(level−1) + race + equipment ItemBonus sums
    public static DerivedStats Derive(Character c);            // ONE constants block (AtkStrWeight=2, MaxHpVitWeight=4,
                                                                // ExpBase=40.0, ExpExponent=2.2, LevelCap=100, …) — design-pass retune target
    public static long ExpToNext(int level);                   // round(40·level^2.2); level ≥ 100 → 0; level < 1 throws
    public static Character GrantExp(Character c, long amount);// multi-level safe; cap freeze; negative throws; Hp/Tp untouched
}

// Story/CharacterRoll.cs (T1.5)
public static class CharacterRoll
{
    public static Character Roll(SeededRng rng, string id, string name); // FIXED draw order: race → base class → Duty → Faith (rng.Pick each)
    public static Character Rename(Character c, string newName);         // null/empty/whitespace throws
}
// Roll output: Level 1, Exp 0, Hp/Tp = StartingRoster.BaseStats(class), equipment all-null, Resistances.None.

// Dungeons/ItemCatalog.cs (T1.1)
public record ItemBonus(int Atk, int Def, int Str, int Vit, int Int, int Wis, int Agi, int Luc);
public record ItemDef(string Id, string Name, string Tier /* T1–T5 */, string Type /* weapon/shield/
    head/armor/accessory/consumable/material/treasure */, ItemBonus? Bonus, int Value);
// starter gear: training_sword (weapon, +Atk2/+Str1, 20g) · wooden_shield (shield, +Def2, 12g) ·
// leather_cap (head, +Def1, 10g) · leather_armor (armor, +Def2/+Vit1, 25g) · copper_ring (accessory, +Agi1/+Luc1, 18g)
// StartingRoster.BaseStats: internal now (fighter 24/6, mage 18/10, acolyte 20/8, rogue 20/6).
```

## Phase 2 tasks (plan §6)

| # | Card | Files | Depends |
|---|---|---|---|
| T2.1 | party.json: full characters (retire CharacterRecord) | CampaignModels.cs, StartingRoster.cs, Poc1 ShowCommand.cs (edits); RosterTests/CampaignFactoryTests/SaveRepositoryTests (append/fix) | phase 1 (unblocked now) |
| T2.2 | Party rules: PartyOps | Models/PartyOps.cs (new) + PartyTests.cs (new) | T2.1 |
| T2.3 | Inventory ops: InventoryOps | Models/InventoryOps.cs (new) + InventoryOpsTests.cs (new) | — (∥ T2.2, disjoint) |

### T2.1 planning notes (orchestrator, pre-grepped)

- `CharacterRecord` ripple (verified 2026-12-21, line numbers PRE-phase-1 — re-grep, RosterTests shifted after T1.5's append):
  - `src/LlmRpg.Core/Models/CampaignModels.cs` — record def + `PartyFile.Active/Reserves` → `IReadOnlyList<Character>`.
  - `src/LlmRpg.Core/Story/StartingRoster.cs` — `Generate()` builds CharacterRecords; two doc comments reference `CharacterRecord.Race/BaseClass`.
  - `src/LlmRpg.Poc1/Commands/ShowCommand.cs` — `PrintMembers(IReadOnlyList<CharacterRecord>)`.
  - Tests: `RosterTests.cs` (existing roster test iterates Active+Reserves), `SaveRepositoryTests.cs` (party sequence-equality comment + two fixture blocks), `CampaignModelsTests.cs` (`CharacterRecordRoundTrips` suite method + a PartyFile fixture + one more record construction).
- `StartingRoster.Generate` keeps: name-deck shuffle (FIRST rng consumption), 4/4 split, ids `char_01`..`char_08`; each recruit then = `CharacterRoll.Roll(rng, id, name)` (4 draws each) — document the combined draw order in the XML comment.
- `CampaignFactory` needs NO signature change (passes PartyFile through) — verify compile only.
- Card Verify includes a CLI regression: `poc1 create --seed 7 --out /tmp/opencode/m1-t21` + `poc1 show --out …` → exit 0, party section prints.
- Suite count stays 24 (appends/fixes only) unless T2.1 adds a suite — keep it at 24.

### T2.2/T2.3 planning notes

- T2.2 `PartyOps.Hire` assigns the next free `char_NN` over active+reserves (documented); `Dismiss` requires ≥1 active remaining (placeholder decision in the card).
- T2.3 convention (the card says "card picks ONE convention and documents it"): **throw on insufficient/negative** — matches the plan §5 sketch ("throws when insufficient/negative").
- Suite count after phase 2: **26** (+`PartyTests`, +`InventoryOpsTests`).

## Fixture facts

- Phase 1 is pure headless computation — no campaign fixture needed. Constants block lives in `Progression.cs` (~L44–88). Class ids / starter-gear ids / BaseStats values are in the API surface above. `CharacterModelTests` pins the exact party.json key set — T2.1 asserts against those keys.
- POC 2's exploration fixture (`/tmp/opencode/poc2-explore/campaigns/campaign_00001092`) still exists but is NOT an M1 dependency; POC-2 map files must never be mutated by M1 work.

## Orchestration conventions (carry forward)

1. One task card = one fresh subagent (`general`). Prompt = plan §2.2 common preamble + the card + referenced Appendix A excerpts + relevant D# decisions + the API surface above.
2. Dispatch strictly sequentially (T2.2 ∥ T2.3 only if the owner explicitly asks). Subagents never commit; the orchestrator verifies each card (build + FULL suite + card commands), commits per phase: `feat(m1): phase 2 — party & save integration`.
3. After the phase commit: write `docs/handoffs/m1-phase-2-handoff.md` and commit it immediately (rule 4 as updated).
4. Tick the plan §2.4 checklist items in the phase commit.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK. M1 is fully headless — no DISPLAY/X11 protocol, no model/GPU.
- CLI regression temp roots under `/tmp/opencode` (never the real XDG save dir).
- Working tree must stay clean between phases; phase-1 changes are ALL committed (`f3c5615`).

## Next steps for the next session

1. Re-verify baseline: `git log --oneline -4` (expect the handoff commit → `f3c5615` → `177ed2d` → `0ed0de3`), `git status --porcelain` (clean), build green, **24 suites green**.
2. Read this doc + plan §6 phase-2 cards (T2.1–T2.3) + §2 (preamble, rules, checklist).
3. Dispatch T2.1 (the ripple phase — CharacterRecord retirement), then T2.2 ∥ T2.3 per the owner's call; verify each; commit the phase; write `m1-phase-2-handoff.md`.
4. Phase 3 (combat skeleton, T3.1–T3.4) follows per plan §2.3 — T3.1 may run ∥ phase 2 only if the owner asks.