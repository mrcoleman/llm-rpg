# M1 handoff — start of Phase 3 (combat engine skeleton)

**Date:** 2026-12-21 · **Handed off after:** Phase 2 (T2.1–T2.3, party & save integration) · **Commit:** `da0c831`
**Plan:** `docs/plans/m1.md` (authoritative — §2 delegation rules, §4 decisions D1–D10, §5 API sketch + file map, §6 task cards T3.1–T3.4 + Appendix A excerpts).

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **26 suites, 0 failures**.
- Commits: `f3c5615` (phase 1) → `da0c831` (phase 2: 12 files, +1933/−133). Working tree clean on `main` (this handoff doc committed on its own right after — rule 4).
- Phase 2 shipped: **T2.1** party.json full characters (`CharacterRecord` retired; `PartyFile.Active`/`Reserves` → `IReadOnlyList<Character>`; `StartingRoster.Generate` rolls full characters via `CharacterRoll.Roll`; Poc1 `ShowCommand` prints full-character rows; test appends/fixes) · **T2.2** `PartyOps` (recruit/swap/dismiss/hire — pure, new lists, documented throw conventions) · **T2.3** `InventoryOps` (gold/shard add & spend, item add/remove with stack merge, `ApplyRewards` — pure, new lists, throw-on-insufficient/negative).
- Suite count 24 → 26 exactly as planned (new: `PartyTests`, `InventoryOpsTests`). Plan progression: 21 → 24 (P1) → **26 (P2)** → 29 (P3) → 30 (P4).
- CLI regression (T2.1 Verify) passed: `poc1 create --name "M1 T2.1 regression" --seed 7 --out /tmp/opencode/m1-t21` + `poc1 show --out …` both exit 0; party.json holds `char_01..char_08`; show prints full-character rows.

## Deviations from the plan (record)

1. **`:02`→`:00` id-format bug (pre-existing since POC-1, fixed in T2.1's scope).** C#'s custom numeric format `"02"` is NOT printf-style `%02d`: it is one zero-placeholder followed by a LITERAL `"2"`, so `$"char_{i + 1:02}"` produced `char_12, char_22, …, char_82` instead of the documented `char_01..char_08`. The bug lived in `StartingRoster` since POC-1 (never caught — no suite asserted the id shape against the documented contract until T2.1). Found by the T2.1 CLI regression, fixed in 7 sites: `StartingRoster.cs` (L114 code + L79 XML doc), `RosterTests.cs` (L91, L96, L252), `CampaignFactoryTests.cs` (L267, L274). Zero `:02` format strings remain in `src/` or `tests/`; the remaining `:02` matches are intentional prose/guard comments (`ChroniclerArcGenerator.cs` L91/L584, `PartyOps.cs` L20 header warning, `PartyTests.cs` L306 regression guard). Suites now assert the documented contract against an implementation that produces it.
2. **T2.1 — `CampaignModelsTests.CharacterRecordRoundTrips` REMOVED rather than converted.** The Character round-trip + exact party.json key set is already pinned by `CharacterModelTests` (T1.3); converting the CharacterRecord test would duplicate coverage. The card said "append/fix" — removal is the cleaner option; recorded here.
3. **T2.1 — `create` requires `--name`.** The plan card's CLI Verify command (`poc1 create --seed 7 --out …`) omits `--name`, but the CLI requires it (`CreateCommand` fails with "create requires --name <name>" when empty). The regression used `create --name "…" --seed 7 --out …`. Card text unchanged; noted for the next session.
4. **Test temp roots under `/tmp/opencode`.** The `CampaignFactoryTests`/`SaveRepositoryTests` helpers were moved to `GetTempPath()/opencode/...` roots to honour the §2.5 environment note (CLI-regression roots live under `/tmp/opencode`, never the real XDG save dir).
5. **T2.3 throw convention (the card delegated the choice).** The card said "card picks ONE convention and documents it": chose **throw on insufficient/negative** (matches the plan §5 sketch). There is NO `HasGold`-style pre-check API — a caller wanting a non-throwing path compares `inv.Gold >= amount` itself. Documented in the `InventoryOps.cs` header.

(Conventions that match the plan — T2.2 throw types, the Hire draw order — are recorded under the API surface below rather than as deviations.)

## New API surface (reference for T3.x prompts)

```csharp
// Models/CampaignModels.cs (T2.1 edit — CharacterRecord RETIRED)
public record PartyFile(
    IReadOnlyList<Character> Active,     // JSON key "active" — full D6 Character records
    IReadOnlyList<Character> Reserves);  // JSON key "reserves"
// CharacterRecord is gone; PartyFile's JSON keys are unchanged. CampaignFactory passes it
// through (no signature change). InventoryFile (unchanged from POC-1): Gold, AmberShards,
// IReadOnlyList<InventoryItem> Items. InventoryItem(ItemId, Qty) is a stack; ItemCatalog.ById
// validates ids.

// Models/PartyOps.cs (T2.2) — pure; every op returns a NEW PartyFile from NEW lists. The
// input is never mutated, including on throwing paths (all throws fire BEFORE any list is built).
public static class PartyOps
{
    // MaxActivePartySize = 6 (private const — §8.1 "up to 6"; tunable, tests pin independently)
    public static PartyFile RecruitToActive(PartyFile party, string reserveId);
        // reserve moves WHOLE reserves→active; active cap (6) throws InvalidOperationException;
        // unknown reserveId throws ArgumentException naming the id.
    public static PartyFile Swap(PartyFile party, string activeId, string reserveId);
        // exchanges the active and reserve slots; both counts hold; unknown id → ArgumentException.
    public static PartyFile Dismiss(PartyFile party, string activeId);
        // active→reserves (appended); last-active (≥1 rule) throws InvalidOperationException;
        // unknown activeId throws ArgumentException.
    public static PartyFile Hire(PartyFile party, SeededRng rng);
        // rolls a fresh level-1 Character → appended to reserves. id = next free char_{n:00}
        // over active+reserves (scan n = 1, 2, 3, …; widens naturally past 99 → "char_100").
        // Draw order (determinism contract): (1) first-name pick + (2) surname pick from
        // StartingRoster.FirstNames/Surnames (internal pools), then (3–6) CharacterRoll.Roll's
        // four draws (race → base class → Duty → Faith). No uniqueness deck (tunable placeholder).
}
// Throw types: unknown id → ArgumentException (naming the id); active cap (≤6) & last-active
// (≥1) → InvalidOperationException (the codebase's state-violation type). Argument validation
// (the id lookup) runs before the state rules. Param named `party` (matches CampaignFactory/
// CharacterRoll style, not the sketch's `p`).

// Models/InventoryOps.cs (T2.3) — pure; every op returns a NEW InventoryFile from NEW lists.
// The input is never mutated, including on throwing paths. Validation order within an op:
// id → qty/amount → held balance. "gold"/"shards" are CURRENCIES, never catalog item ids.
public static class InventoryOps
{
    public static InventoryFile AddGold(InventoryFile inv, int amount);    // amount ≥ 0 (0 = no-op)
    public static InventoryFile SpendGold(InventoryFile inv, int amount);  // insufficient → InvalidOperationException
    public static InventoryFile AddShards(InventoryFile inv, int amount);
    public static InventoryFile SpendShards(InventoryFile inv, int amount);
    public static InventoryFile AddItems(InventoryFile inv, IReadOnlyList<InventoryItem> items);
        // merges stacks by item_id (qty summed; existing stacks keep position; new ids append in
        // input order; duplicates WITHIN one call merge). EVERY id validated via ItemCatalog.ById
        // and EVERY qty ≥ 1 BEFORE anything is built. Unknown id → KeyNotFoundException (names id);
        // qty ≤ 0 → ArgumentOutOfRangeException.
    public static InventoryFile RemoveItem(InventoryFile inv, string itemId, int qty);
        // qty ≥ 1; removing more than held → InvalidOperationException (no partial removal); the
        // stack is dropped entirely when it empties. Unknown id → KeyNotFoundException.
    public static InventoryFile ApplyRewards(InventoryFile inv, int gold, int shards, IReadOnlyList<InventoryItem> items);
        // composition AddGold → AddShards → AddItems. All-or-nothing: the first invalid part throws
        // and the input is left untouched.
}
// Throw types: negative amount / qty ≤ 0 → ArgumentOutOfRangeException; unknown item id →
// KeyNotFoundException (ItemCatalog.ById idiom); overspend / insufficient removal →
// InvalidOperationException (naming the held amount).
```

**Phase 3 relevance:** `CombatFlow` (T3.4) consumes `InventoryOps.ApplyRewards` (victory gold/items), `InventoryOps.SpendGold` (TPK penalty via `CombatRewards.TpkPenaltyGold`), and `Progression.GrantExp` (victory XP, D9 equal split). `PartyOps` is not used by combat directly, but the T4.1 acceptance suite asserts the ≤6-active rule end-to-end through it.

## Phase 3 tasks (plan §6)

| # | Card | Files | Depends |
|---|---|---|---|
| T3.1 | Combatants + monster stats | `Combat/CombatModels.cs`, `Combat/MonsterStats.cs` (new); `MonsterStatsTests.cs` (new) | T1.4 (phase 1) — ∥ phase 2 |
| T3.2 | Combat engine core | `Combat/CombatEngine.cs` (new); `CombatEngineTests.cs` (new) | T3.1 |
| T3.3 | Battle rewards | `Combat/CombatRewards.cs` (new); `CombatEngineTests.cs` (append) | T3.2 |
| T3.4 | CombatFlow: headless campaign-integrated battle | `Combat/CombatFlow.cs` (new); `CombatFlowTests.cs` (new) | T3.3, T2.1, T2.3 |

### Phase 3 entry criteria

- Phase 2 complete & committed (`da0c831`); tree clean; **26 suites green**. ✓
- T3.1 needs only phase 1 (Progression) and touches disjoint files → it *could* have run ∥ phase 2; phase 2 is now done, so dispatch **sequentially**: T3.1 → T3.2 → T3.3 → T3.4 (shared engine files).
- Combat API target (§5 sketch, plan L248–292): `Combatant` (+ `FromCharacter`), `MonsterStats.ForParty/ForBoss`, `CombatEngine.Simulate`, `BattleRewards`/`CombatRewards`, `CombatFlow.RunBattle`. Keep signatures stable across cards.
- Relevant decisions for Phase 3 prompts: **D1** (combat = deterministic skeleton, placeholder formulas), **D3** (monster stats = archetype derivation, no per-species table), **D5** (skills data-only; engine actions Attack/Guard/Flee only), **D7** (all numbers tunable placeholders), **D8** (TPK: engine returns `Defeat`; the 10% gold penalty is computed by the caller), **D9** (XP equal split among active members on victory).
- Appendix A excerpts to paste into each Phase 3 card: **A.5** (§9 resistance/initiative lines), **A.6** (§12.3 scaling), **A.7** (§5.2 inventory/party lines). Read plan §Appendix A for the verbatim blocks.

### T3.1 planning notes (orchestrator)

- `Combatant.FromCharacter` goes via `Progression.Derive`/`Attributes`; hp/tp clamped to max; `IsPlayer = true`; carries `Agi` for initiative.
- `MonsterStats.ForParty(themeId, partyId, dungeonLevel, size)`: resolve the `PartyDef` via `ThemeCatalog` (party id must belong to the theme); per-monster stats = band archetype vector × `LevelScaling.StatMultiplier(dungeonLevel)` applied to HP/ATK/DEF; resistances from the theme `ElementalHook` (crypt→Holy/Dark, ember→Fire, frost→Ice; placeholder magnitudes); ids `<partyId>_<i>`.
- `MonsterStats.ForBoss(themeId, bossId, dungeonLevel)`: via `BossCatalog` (unknown id / theme mismatch throws); ONE combatant: band-2 archetype × multiplier × boss bonus (placeholder ×2.0, `IsBoss = true`, name from `BossDef`). Minions/composition deferred (D3).
- Suite count after phase 3: **29** (+`MonsterStatsTests`, +`CombatEngineTests`, +`CombatFlowTests`).

## Fixture facts

- Phase 2 is pure headless computation — no campaign fixture needed beyond the disposable CLI-regression campaign `/tmp/opencode/m1-t21`. Constants: `PartyOps.MaxActivePartySize = 6`; the `Progression` constants block (~L44–88). Class ids / starter-gear ids / BaseStats values are in the phase-1 handoff's API surface.
- POC 2's exploration fixture (`/tmp/opencode/poc2-explore/campaigns/campaign_00001092`) still exists but is NOT an M1 dependency; POC-2 map files must never be mutated by M1 work.
- Phase 3 (T3.4) will need a seeded campaign fixture in a temp-root repo under `/tmp/opencode` for `CombatFlowTests`.

## Orchestration conventions (carry forward)

1. One task card = one fresh subagent (`general`). Prompt = plan §2.2 common preamble + the card verbatim + referenced Appendix A excerpts + relevant D# decisions + the API surface above (latest).
2. Dispatch strictly sequentially (T3.2 ∥ others only if the owner explicitly asks). Subagents never commit; the orchestrator verifies each card (build + FULL suite + card commands), commits per phase: `feat(m1): phase 3 — combat engine skeleton`.
3. After the phase commit: write `docs/handoffs/m1-phase-3-handoff.md` and commit it immediately (rule 4).
4. Tick the plan §2.4 checklist items (T3.1–T3.4) in the phase commit.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK. M1 is fully headless — no DISPLAY/X11, no model/GPU.
- CLI-regression temp roots under `/tmp/opencode` (never the real XDG save dir).
- Working tree must stay clean between phases; phase-2 changes are ALL committed (`da0c831`).

## Next steps for the next session

1. Re-verify baseline: `git log --oneline -4` (expect the handoff commit → `da0c831` → `f3c5615` → `177ed2d`), `git status --porcelain` (clean), build green, **26 suites green**.
2. Read this doc + plan §6 phase-3 cards (T3.1–T3.4) + §2 (preamble, rules, checklist) + Appendix A excerpts (A.5/A.6/A.7).
3. Dispatch T3.1 (combatants + monster stats), then T3.2 → T3.3 → T3.4 sequentially; verify each; commit the phase; write `m1-phase-3-handoff.md`.
4. Phase 4 (acceptance + sign-off, T4.1–T4.2) follows per plan §2.3.