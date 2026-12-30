# M1 handoff — start of Phase 4 (acceptance + sign-off)

**Date:** 2026-12-21 · **Handed off after:** Phase 3 (T3.1–T3.4, combat engine skeleton) · **Commit:** `ee709e1`
**Plan:** `docs/plans/m1.md` (authoritative — §2 delegation rules, §4 decisions D1–D10, §5 API sketch + file map, §6 task cards T4.1–T4.2 + Appendix A excerpts).

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **29 suites, 0 failures**.
- Commits: `f3c5615` (phase 1) → `da0c831` (phase 2) → `ee709e1` (phase 3: 9 files, +3454/−4). Working tree clean on `main` (this handoff doc committed on its own right after — rule 4).
- Phase 3 shipped: **T3.1** `Combat/CombatModels.cs` (`Combatant` record + `FromCharacter`) + `Combat/MonsterStats.cs` (`ForParty`/`ForBoss` archetype derivation) + `MonsterStatsTests.cs` · **T3.2** `Combat/CombatEngine.cs` (seeded turn loop: initiative, attack/guard/flee, enemy AI, log, FinalState) + `CombatEngineTests.cs` · **T3.3** `Combat/CombatRewards.cs` (victory xp/gold/loot + TPK penalty; appended to `CombatEngineTests.cs`) · **T3.4** `Combat/CombatFlow.cs` (headless campaign-integrated battle: load party+inventory → engine → §9 resolution → atomic write) + `CombatFlowTests.cs`.
- Suite count 26 → 29 exactly as planned (new: `MonsterStatsTests`, `CombatEngineTests`, `CombatFlowTests`). Plan progression: 21 → 24 (P1) → 26 (P2) → **29 (P3)** → 30 (P4).
- §2.4 checklist T3.1–T3.4 ticked `[x]` in the phase-3 commit.

## Deviations from the plan (record)

All four cards made documented in-code judgment calls; none contradicts the plan's contracts (D1/D3/D5/D7/D8/D9 honoured). Recorded for the next session:

1. **T3.1 — tested all 27 v1 parties, not "9".** The T3.1 card's Verify said "9 parties"; the actual v1 `ThemeCatalog` ships **27** party defs (3 themes × 9 bands). The suite enumerates every one (the card's "9" was a miscount of the band count per theme). No behaviour change — the invariant (band archetype × `StatMultiplier`, resistances from `ElementalHook`, ids `<partyId>_<i>`) is asserted across the full pool.
2. **T3.2 — `DamageModel` block + `Probe` seed-scan.** The engine's damage/accuracy/crit resolution lives in one internal `DamageModel` constants block (D7 tunable); tests that need a guaranteed landing/win use a `Probe` seed-scan idiom (scan seeds until the scenario qualifies) rather than a pinned seed. Documented in `CombatEngine.cs` / `CombatEngineTests.cs`.
3. **T3.3 — gold is the LITERAL formula (no jitter); `dungeonLevel ≥ 1` guard added.** Gold = seeded base (10–40) × `LevelScaling.StatMultiplier(dungeonLevel)`, `(int)Math.Round`, **without** the `StubArcGenerator` 0.8–1.2 jitter — one tunable multiplier instead of two (documented in the `CombatRewards.cs` header). XP pool = `8 + 4·dungeonLevel` (the card's example), TOTAL only (D9 split left to T3.4). An extra `dungeonLevel < 1 → ArgumentOutOfRangeException` guard was added (not in the card) to guarantee the documented Xp/Gold-positivity invariant for every accepted input, matching the `MonsterStats.ForParty` size-guard idiom. RNG draw order (determinism): ① gold base `rng.NextInt(10, 41)` → ② item count `rng.NextInt(0, 3)` → ③ one `rng.Pick(theme.ItemPool)` per item.
4. **T3.4 — reward-rng derivation, xp-split remainder, Hp clamp, mapping.** Four documented calls (all in the `CombatFlow.cs` header): (a) **reward rng = a FRESH `new SeededRng(battleSeed)`** — a separate stream instance from the engine's (both seed from `battleSeed`, but two instances consume independent SplitMix64 streams, so reward draws never interfere with battle rolls); (b) **xp-split remainder DROPPED** — `rewards.Xp / party.Active.Count` integer division, every active member gains the same floor share (D9 equal split; participation rule deferred to the combat design pass); (c) **persisted-Hp clamp `Math.Max(0, snapshot.Hp)`** — the engine's dead = Hp ≤ 0 may overshoot below 0, so a fallen member persists Hp 0 (the card's defeat note, D8 — Cathedral revive is M2); Tp persists as FinalState Tp; (d) **FinalState→member mapping by Id** (`FirstOrDefault(c => c.Id == member.Id)`, robust; roster ids unique) with a documented `InvalidOperationException` if a snapshot were ever missing (impossible — the engine snapshots every combatant). Order: `GrantExp` (never touches Hp/Tp) → `ApplyRewards`/`SpendGold` → Hp/Tp overlay. **Fled is NOT reachable through `RunBattle`** (the placeholder policy always attacks) — noted in the suite header; flee mechanics remain covered by `CombatEngineTests`.

(Conventions that match the plan — the §9 resolution branches, the atomic party+inventory write, the dungeon-files-untouched invariant — are recorded under the API surface below rather than as deviations.)

## New API surface (reference for T4.x prompts)

All five files are `namespace LlmRpg.Core.Combat` (file-scoped). Signatures match the plan §5 sketch (L248–292) — **keep them stable**.

```csharp
// Combat/CombatModels.cs (T3.1)
public record Combatant(string Id, string Name, bool IsPlayer, bool IsBoss,
    int Hp, int Tp, int MaxHp, int MaxTp, int Agi, int Atk, int Def, int MDef,
    int Hit, int Eva, int Crt, CharacterResistances Resistances)
{
    public static Combatant FromCharacter(Character c);  // via Progression.Derive/Attributes;
}   // Hp/Tp CLAMPED to max; IsPlayer = true; carries Agi for initiative. Null c → ArgumentNullException.

// Combat/MonsterStats.cs (T3.1) — archetype derivation (D3), no per-species table.
public static class MonsterStats
{
    // per-monster stats = band archetype vector × LevelScaling.StatMultiplier(dungeonLevel) on HP/ATK/DEF;
    // resistances from the theme ElementalHook (crypt→Holy/Dark, ember→Fire, frost→Ice; magnitude 2);
    // ids "<partyId>_<i>". Unknown theme → KeyNotFoundException; partyId not in the theme / size < 1
    // → ArgumentException NAMING the id/size.
    public static IReadOnlyList<Combatant> ForParty(string themeId, string partyId, int dungeonLevel, int size);
    // ONE combatant: band-2 archetype × multiplier × BossStatBonus (2.0), IsBoss = true, name from BossDef.
    // Unknown boss id / theme mismatch → ArgumentException. Minions/composition deferred (D3).
    public static IReadOnlyList<Combatant> ForBoss(string themeId, string bossId, int dungeonLevel);
}
// Tunables (D7): BossStatBonus = 2.0, ElementalResistanceMagnitude = 2.

// Combat/CombatEngine.cs (T3.2) — ONE SeededRng(request.Seed); dead = Hp ≤ 0 (Hp may overshoot below 0).
public enum  BattleOutcome { Victory, Defeat, Fled }
public enum  BattleActionKind { Attack, Guard, Flee }
public record BattleLogEntry(int Round, string ActorName, string Action, string Detail);
public record BattleRequest(long Seed, IReadOnlyList<Combatant> Party,
    IReadOnlyList<Combatant> Enemies, int MaxRounds = 100);
public record BattleContext(int Round, Combatant Actor,
    IReadOnlyList<Combatant> LivingParty, IReadOnlyList<Combatant> LivingEnemies);
public record BattleAction(BattleActionKind Kind, string? TargetId);
public record BattleResult(BattleOutcome Outcome, int Rounds,
    IReadOnlyList<BattleLogEntry> Log, IReadOnlyList<Combatant> FinalState);
public static class CombatEngine
{
    public static BattleResult Simulate(BattleRequest request, Func<BattleContext, BattleAction> partyPolicy);
}
// FinalState is in Party-then-Enemies order (living AND dead). Null request/policy/Party/Enemies →
// ArgumentNullException; policy returns null → ArgumentNullException; unknown action kind →
// ArgumentOutOfRangeException. Empty/degenerate party → Defeat (rounds 0). Internal tunables (D7):
// PhysicalResistanceCapPercent = 90, GuardTpGain = 2, MinDamage = 1.

// Combat/CombatRewards.cs (T3.3) — ForVictory returns the TOTAL xp pool (D9 split is the CALLER's job).
public record BattleRewards(int Xp, int Gold, IReadOnlyList<InventoryItem> Items);
public static class CombatRewards
{
    // Xp = 8 + 4·dungeonLevel (TOTAL); Gold = base(10–40) × StatMultiplier(dungeonLevel); 0–2 items qty 1.
    // Unknown theme → KeyNotFoundException; null rng → ArgumentNullException; dungeonLevel < 1 →
    // ArgumentOutOfRangeException. Determinism: fixed draw order (gold base → item count → item picks).
    public static BattleRewards ForVictory(string themeId, int dungeonLevel, SeededRng rng);
    public static int TpkPenaltyGold(int partyGold);   // partyGold / 10 (integer division); negative → ArgumentOutOfRangeException
}
// Tunables (D7, one block): XpBase = 8, XpPerLevel = 4, GoldBaseMin = 10, GoldBaseMaxExclusive = 41,
// ItemCountMaxExclusive = 3, ItemStackQty = 1, TpkGoldDivisor = 10.

// Combat/CombatFlow.cs (T3.4) — the ONE entry point composing T3.1–T3.3 with the save repository.
public record CombatFlowResult(BattleOutcome Outcome, BattleRewards? Rewards,
    int GoldPenalty, PartyFile Party, InventoryFile Inventory);
public static class CombatFlow
{
    public static CombatFlowResult RunBattle(SaveRepository repo, string campaignId,
        string themeId, string partyId, int dungeonLevel, int size, long battleSeed);
}
// Flow: load party+inventory → active members → Combatant.FromCharacter (reserves sit out); enemies =
// MonsterStats.ForParty; engine under the PLACEHOLDER always-attack-first-living-enemy policy (M5 supplies
// the real one); §9 resolution (Victory: D9 equal xp split + ApplyRewards + FinalState Hp/Tp overlay;
// Defeat: TpkPenaltyGold + SpendGold, dead persist Hp 0; Fled: no rewards/penalty, Hp/Tp still persisted);
// atomic WriteParty + WriteInventory on EVERY outcome. NEVER touches a dungeon file (dungeon state persists,
// D8); NO autosave semantics (M2 owns triggers). Null repo → ArgumentNullException; unknown partyId →
// ArgumentException (propagated from MonsterStats.ForParty) BEFORE any write.
```

**Phase 4 relevance:** the T4.1 acceptance suite drives Core **directly** (no CLI, no window) and exercises this whole surface plus the Phase 1/2 APIs: `CombatEngine.Simulate` (combat determinism + N=20 sims), `CombatFlow.RunBattle` (save round-trip), `MonsterStats`/`CombatRewards` (scaling), `Progression`/`ClassTree` (progression/class-tree invariants), `PartyOps` (≤6-active rule), `CampaignFactory`/`SaveRepository` (determinism + round-trip), and the dungeon generator (map regression).

## Phase 4 tasks (plan §6)

| # | Card | Files | Depends |
|---|---|---|---|
| T4.1 | M1 acceptance suite (§20 gate, headless) | `tests/LlmRpg.Core.Tests/M1AcceptanceTests.cs` (new — the 30th suite) | all previous phases |
| T4.2 | README + regression + M1 sign-off | `README.md` (edit); no code | T4.1 |

### Phase 4 entry criteria

- Phase 3 complete & committed (`ee709e1`); tree clean; **29 suites green**. ✓
- Dispatch **sequentially**: T4.1 → T4.2 (T4.2 depends on T4.1's green run as sign-off evidence).
- T4.1 is a SINGLE new suite file (`M1AcceptanceTests.cs`) — no src changes, no other suite touched. Suite count 29 → **30**.
- Relevant decisions for Phase 4 prompts: **D7** (all numbers tunable — acceptance asserts invariants/bounds, never magic outputs), **D8** (TPK penalty computed by the caller), **D9** (xp equal split), plus the §20/§18 acceptance invariants (A.1).
- Appendix A excerpts to paste into the T4.1 card: **A.1** (§20 M1 row + §18 Core testing — the gate), **A.3** (§8.2 class tree — 20 classes, thresholds 10/20), **A.4** (§8.3 stats/XP — `exp_to_next ≈ round(40·level^2.2)`, Lv 24 → 44,000), **A.6** (§12.3 scaling bands). Read plan §Appendix A for the verbatim blocks.

### T4.1 planning notes (orchestrator)

The acceptance suite encodes the **§20 M1 gate** in seven checks (drive Core directly — no CLI, no window):

1. **Map regression** — same campaign seed → byte-identical dungeon files; different seeds → different maps; spot-check BFS entrance→exit reachability on one campaign (the "seeded maps deterministic & connected" half of §20 — connectivity is already proven by `GeneratorTests`; keep this a LIGHT re-check).
2. **Character determinism** — same seed → identical roster (party JSON) + identical derived stats per character.
3. **Class-tree invariants** — 20 classes; thresholds 10/20; every base line has 2 branches + 2 elites (4 base × (1 base + 2 branch + 2 elite) = 20).
4. **Progression invariants** — `ExpToNext` anchor (Lv 24 ≈ 43.5k–44k, i.e. `round(40·24^2.2)`), cap 100 (`ExpToNext(100) = 0`), multi-level `GrantExp` correctness.
5. **Combat determinism + sims** — same request → identical `Log`/`Result` twice; **N=20** battles across 3 themes × 3 dungeon levels × 2 party compositions all terminate (Victory/Defeat/Fled; no exceptions; `Rounds ≤ MaxRounds`).
6. **Save round-trip** — campaign create → `CombatFlow` battle → `party.json`/`inventory.json`/`world.json` re-read equal what was written; dungeon map files unchanged after battle.
7. **Party rules** — ≤6 active enforced end-to-end via `PartyOps`.

- **This green run IS the M1 headless sign-off evidence** — record the output tail (`[runner] 30 suite(s), 0 failure(s). OK`) in the phase-4 commit.
- Use the temp-root idiom (`NewTempRoot`/`CleanupTempRoot` under `Path.GetTempPath()/opencode`) + `CampaignFactory`/`SaveRepository` fixtures, mirroring `CampaignFactoryTests`/`CombatFlowTests`. Helpers: `Checks.Equal/True/Between/NotNull` + a local `Throws` helper.

## Fixture facts

- Phase 3 is pure headless computation. `CombatFlowTests` uses a temp-root repo under `/tmp/opencode` (created/cleaned per test) with a seeded campaign fixture: `new CampaignFactory().Create(new CampaignOptions(name, premise, seed, new SaveRepository(root), null))` → `summary.Id` (`campaign_<seed:x8>`; 4 active + 4 reserves, all LEVEL 1; 100 gold / 0 amber shards / no items). Deterministic given the seed.
- POC 2's exploration fixture (`/tmp/opencode/poc2-explore/campaigns/campaign_00001092`) still exists but is NOT an M1 dependency; **POC-2 map files must never be mutated by M1 work.**
- Phase 4: T4.1 needs a seeded campaign fixture in a temp-root repo under `/tmp/opencode` (the acceptance suite reuses the `CampaignFactoryTests`/`CombatFlowTests` idiom); T4.2's CLI regression uses `/tmp/opencode/m1-reg` (`poc2 walk --create --seed 4242`).

## Orchestration conventions (carry forward)

1. One task card = one fresh subagent (`general`). Prompt = plan §2.2 common preamble + the card verbatim + referenced Appendix A excerpts + relevant D# decisions + the API surface above (latest).
2. Dispatch strictly sequentially (T4.1 → T4.2). Subagents never commit; the orchestrator verifies each card (build + FULL suite + card commands), commits per phase.
3. After the phase commit: write `docs/handoffs/m1-phase-4-handoff.md` and commit it immediately (rule 4).
4. Tick the plan §2.4 checklist items (T4.1, T4.2) in the phase commit.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK. M1 is fully headless — no DISPLAY/X11, no model/GPU.
- CLI-regression temp roots under `/tmp/opencode` (never the real XDG save dir).
- Working tree must stay clean between phases; phase-3 changes are ALL committed (`ee709e1`).

## Next steps for the next session

1. Re-verify baseline: `git log --oneline -4` (expect the handoff commit → `ee709e1` → `7a08551` → `da0c831`), `git status --porcelain` (clean), build green, **29 suites green**.
2. Read this doc + plan §6 phase-4 cards (T4.1–T4.2) + §2 (preamble, rules, checklist) + Appendix A excerpts (A.1/A.3/A.4/A.6).
3. Dispatch T4.1 (M1 acceptance suite — the 30th suite), then T4.2 (README + regression + sign-off); verify each; commit the phase; write `m1-phase-4-handoff.md`.
4. Final commit (T4.2): `feat(m1): characters, class tree, combat skeleton — M1 complete`. M1 done → M2 town hub next (scope preview §7/§20).