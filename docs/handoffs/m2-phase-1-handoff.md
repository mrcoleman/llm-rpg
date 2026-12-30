# M2 handoff — Phase 1 complete (town domain I: time + shops)

**Date:** 2026-12-21 · **Handed off after:** Phase 1 (T1.1–T1.4) · **Commit:** `5c0a3d9`
**Plan:** `docs/plans/m2.md` (§2 delegation rules, §4 decisions D1–D13, §5 API sketch, §6 task cards, §7 deferred scope, Appendix A). **Decisions D1–D13 owner-confirmed 2026-12-21** before phase 1 dispatch.

## State at handoff

- Build `dotnet build llm-rpg.slnx -c Release` green (0 warnings / 0 errors); tests `dotnet run --project tests/LlmRpg.Core.Tests -c Release` green — **33 suites, 0 failures**.
- Suite progression: 30 → 31 (T1.1 `TownTimeTests`) → 32 (T1.2 `ShopTests`) → 32 (T1.3 append) → **33 (T1.4 `BlacksmithTests`)** — exactly as planned (§2.3).
- Commits (M2 chain so far): `11dd60e` (plan) → `5e75368` (plan fix: rare stock) → `fd1b9d7` (plan fix: shop order) → `37e753a` (chore: ignore `.pi/`) → `5c0a3d9` (phase 1). Working tree clean on `main` (this handoff doc committed on its own right after — rule 4).
- §2.4 tracking checklist: T1.1–T1.4 ticked `[x]` (rode in the phase commit).

## What phase 1 shipped

- **T1.1** — `Town/TownTime.cs`: `TimeOfDay` enum + `ToJson`/`FromJson`/`AfterRest` (D13 — rest → next morning is the ONE M2 advance rule); `CampaignMeta` gains `time` as the LAST optional parameter (D3 — a campaign.json without the key deserializes to `"morning"`; `CampaignFactory` unchanged, verified).
- **T1.2** — `Town/ShopCatalog.cs`: `ShopDef` + `All` ([blacksmith, apothecary] — §7 table order) + `ById` + `Stock` (apothecary = consumables + materials + rare items; blacksmith = the 5 equipment types; treasure reaches a shop ONLY via the apothecary rare-stock rule — D4) + pricing (`BuyPriceGold` = Value, `SellPriceGold` = floor(Value/2), `IsRare` = Value ≥ 40, `BuyPriceShards` = ceil(Value/10)); 3 material items in `ItemCatalog` (`iron_ingot`/`leather_strip`/`enchanted_dust`).
- **T1.3** — `Town/ShopOps.cs`: pure `Buy`/`Sell` composing M1 `InventoryOps` (spend-then-add / remove-then-add-gold); throw conventions — unknown id → `KeyNotFoundException` naming the id, qty < 1 → `ArgumentOutOfRangeException`, insufficient funds → `InvalidOperationException` via the currency ops (leaned on, never re-implemented); validation order id → qty → balance.
- **T1.4** — `Town/BlacksmithOps.cs`: `CraftRecipe(Id, Name, Kind, OutputItemId, Inputs, GoldCost, ShardCost)` + ONE `Recipes` table (3 craft + 3 upgrade; `upgrade_steel_sword` carries the 5-shard "rising cost" on the T3 result) + `Craft`/`Upgrade` through a shared pure `Apply` (consume → spend → add; all-or-nothing); 4 crafted variants in `ItemCatalog` (`steel_sword`/`studded_leather_armor`/`ironwood_shield` T2, `runed_steel_blade` T3 — all Value < 40, the D4 rare set untouched).

## Deviations from the plan (record)

1. **Pre-dispatch plan fix (committed `5e75368`):** T1.2 rare-stock ambiguity — the card said "apothecary stocks … rare items per D4" AND "neither stocks treasure", while every current rare item (Value ≥ 40) IS a treasure. Resolved in the plan: the apothecary's rare stock = `IsRare` items (magma_pearl/rime_pearl/amber_ruby, shard-priced — the §10 "Apothecary rare stock" shard sink); the blacksmith stocks no rare/treasure. D4 + the card were amended before dispatch.
2. **Post-dispatch plan fix (committed `fd1b9d7`):** T1.2 shop order — the card pinned `All` = [apothecary, blacksmith] *"(§7 table order)"*, but the spec table lists **Blacksmith's Forge first** (L229–230). The subagent followed the explicit list and flagged the mismatch; the orchestrator aligned code + test + plan with the stated intent (§7 order: blacksmith first).
3. **T1.4 API refinement (dispatch note; §5 sketch updated in the phase commit):** `CraftRecipe` gains `Kind` ("craft" | "upgrade") — the plan's sketch had no kind marker, but the card requires `Craft`/`Upgrade` to reject wrong-kind recipe ids.
4. **T1.1 judgment calls:** `FromJson` casing-insensitive (the `SnakeCaseEnumConverter` lenient precedent; whitespace NOT trimmed); null → `ArgumentNullException`; `ToJson` on an out-of-range cast → `ArgumentOutOfRangeException`.
5. **T1.3 judgment calls:** out-of-stock / unknown item id → `KeyNotFoundException` naming the id; `Sell` validates `shopId` too (symmetric with `Buy`); guard order follows `InventoryOps` (id → qty → balance); NO constants block in `ShopOps` (every price delegated to `ShopCatalog`'s D4 block — documented in the file header).
6. **T1.4 judgment calls:** the T3 result is a weapon (`runed_steel_blade`, Value 39 < 40) rather than a treasure accessory — a ≥ 40 treasure would break `ShopTests`' pinned rare set and the "blacksmith stocks no rare item" invariant, and `ShopTests.cs` is not editable in this card; wrong-kind recipe → `InvalidOperationException` (the codebase's state-violation type); the consume → spend → add chain leans on `InventoryOps` throws (error order inputs → gold → shards); the `ItemCatalog` header comment was left untouched (append-only instruction — the new blocks carry their own comments).
7. **Harness artifacts:** `.pi/` (swarm state) and `agent.md` (a subagent-generated repo map — accurate but drifting, e.g. "30 suites") appeared untracked during phase 1. Both are gitignored (chore commits `37e753a` + the handoff commit) so the tree stays clean; `agent.md` was NOT committed (stale, duplicates README).

## New API surface (reference for the next phase's prompts)

```csharp
// Town/TownTime.cs (T1.1)
public enum TimeOfDay { Morning, Afternoon, Evening, Night }
public static class TownTime
{
    public static string ToJson(TimeOfDay time);                 // "morning"|"afternoon"|"evening"|"night"
    public static TimeOfDay FromJson(string value);              // casing-insensitive; throws ArgumentException (null → ArgumentNullException)
    public static (int Day, TimeOfDay Time) AfterRest(int day);  // (day + 1, Morning)
}
// Models/CampaignModels.cs — CampaignMeta's LAST optional parameter is now:
//   [property: JsonPropertyName("time")] string Time = "morning"

// Town/ShopCatalog.cs (T1.2)
public record ShopDef(string Id, string Name, string Kind);      // "apothecary" | "blacksmith"
public static class ShopCatalog
{
    public static IReadOnlyList<ShopDef> All { get; }            // [blacksmith, apothecary] — §7 order
    public static ShopDef ById(string id);                       // KeyNotFoundException
    public static IReadOnlyList<ItemDef> Stock(string shopId);   // D4 derivation
    public static int BuyPriceGold(ItemDef item);                // Value
    public static int SellPriceGold(ItemDef item);               // floor(Value / 2)
    public static bool IsRare(ItemDef item);                     // Value >= 40
    public static int BuyPriceShards(ItemDef item);              // rare: ceil(Value / 10); else 0
}

// Town/ShopOps.cs (T1.3) — pure; NEW InventoryFile; input never mutated (throwing paths included)
public static class ShopOps
{
    public static InventoryFile Buy(InventoryFile inv, string shopId, string itemId, int qty);
    public static InventoryFile Sell(InventoryFile inv, string shopId, string itemId, int qty);
}
// Throws: KeyNotFoundException (unknown shop/item id, out-of-stock buy) · ArgumentOutOfRangeException (qty < 1)
//       · InvalidOperationException (insufficient funds via SpendGold/SpendShards; sell-over-held via RemoveItem)

// Town/BlacksmithOps.cs (T1.4) — pure; NEW InventoryFile
public record CraftRecipe(string Id, string Name, string Kind /* craft|upgrade */,
    string OutputItemId, IReadOnlyList<InventoryItem> Inputs, int GoldCost, int ShardCost);
public static class BlacksmithOps
{
    public static IReadOnlyList<CraftRecipe> Recipes { get; }    // 3 craft + 3 upgrade
    public static InventoryFile Craft(InventoryFile inv, string recipeId);
    public static InventoryFile Upgrade(InventoryFile inv, string recipeId);
}
// Throws: KeyNotFoundException (unknown recipe id) · InvalidOperationException (wrong kind; input
//         shortfall via RemoveItem; unaffordable gold/shards via SpendGold/SpendShards)

// ItemCatalog additions (T1.2 + T1.4 — append-only; every pre-existing entry byte-identical):
//   materials:  iron_ingot (T1, 12) · leather_strip (T1, 8) · enchanted_dust (T2, 20)
//   crafted:    steel_sword (T2 weapon, 35) · studded_leather_armor (T2 armor, 38)
//               ironwood_shield (T2 shield, 30) · runed_steel_blade (T3 weapon, 39)
```

## Planning notes for phase 2

- **T2.1 `TownServices`** — pure ops; ONE constants block (D6 eat/drink restore placeholder, D7 revive shard cost + heal fraction, D8 eat gold cost). `Rest(CampaignMeta, PartyFile)` → (meta, party): heals active AND reserves to `Progression.Derive` maxima, applies `TownTime.AfterRest`. `Eat`/`Revive` charge via the `InventoryOps` throw conventions (T1.3 pattern). `Revive` validates: active member, fallen (Hp ≤ 0), shards suffice; heal to half MaxHp (rounded up).
- **T2.2 `ClassChange.Change(c, targetId)`** — validate via `ClassTree.CanChangeTo(c.ClassId, target, c.Level)`; unknown target propagates `ClassTree.ById`'s `KeyNotFoundException`; Level/Exp/Equipment/Resistances/Duty/Faith preserved; Hp/Tp clamped to the NEW class's maxima via `Progression.Derive`.
- **T2.3 `SaveRepository.ListCampaigns`** — enumerate `<root>/campaigns/campaign_*`; read each campaign.json (missing/corrupt → skip silently, never throw); `CampaignInfo(Id, Name, Day, Status, CastleVariant, PartyAvgLevel)`; PartyAvgLevel via `ReadParty` (missing party.json → 0); ordinal id order; missing `campaigns/` dir → empty list. Append to `SaveRepositoryTests` (suite count stays 33).
- **Fixture facts:** starter inventory = 100 gold / 0 amber shards / no items (`CampaignFactory` D6); roster = 4 active + 4 reserves, ids `char_01`..`char_08`; the stub arc's castle variant flows into `campaign.json`.
- **Observation for later milestones:** there is NO equip op in M2 — town ops never touch `Character.Equipment` slots (status screen shows empty slots at start). Equipping belongs to the M5/M7 gear pass; do not add it in phase 2.

## Environment notes

- Repo `/media/markc/models/projects/games/llm-rpg`, .NET 10 SDK. Phases 1–2 are fully headless — no DISPLAY/X11, no model/GPU (M2 has NO inference path at all, D1).
- Test/CLI temp roots under `/tmp/opencode` — never the real XDG save dir (`~/.local/share/llm-rpg`).
- `.pi/` + `agent.md` are gitignored harness artifacts — leave them alone (do not commit, do not delete).
- Working tree must stay clean between phases; all phase-1 changes are committed (`5c0a3d9` + this handoff).

## Next steps for the next session

1. Re-verify baseline: `git log --oneline -5` (expect this handoff commit → `5c0a3d9` → `37e753a` → `fd1b9d7` → `5e75368`), `git status --porcelain` (clean), build green, **33 suites green**.
2. Read this doc + `docs/plans/m2.md` §6 phase-2 cards (T2.1–T2.3) + §4 decisions D6/D7/D8/D11/D12 + the Appendix A excerpts the cards reference.
3. Dispatch phase 2: T2.1 → T2.2 → T2.3 (disjoint files; default sequential), verifying each card yourself (build + FULL suite + card commands); then the phase commit `feat(m2): phase 2 — town domain II: services + lifecycle` + `docs/handoffs/m2-phase-2-handoff.md` as its own commit.
