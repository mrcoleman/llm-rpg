namespace LlmRpg.Core.Combat;

// Identity-based resolution of BattleLogEntry actor/target slots for
// presentation (floating numbers, turn-order tokens). The engine stamps
// every entry with ActorIndex / TargetIndexes into the battle's stable
// working order (party then enemies — the FinalState order); presentation
// must resolve slots from those indices, never by re-parsing Detail text
// or matching ActorName, because combatant names routinely repeat (e.g.
// two "giant_rat" enemies). An entry without identity resolves to -1 /
// empty — callers skip it rather than guessing a same-named combatant.

/// <summary>Pure slot resolution from <see cref="BattleLogEntry"/> identity indices (validated against the battle's slot count). No name matching anywhere: a missing or out-of-range index resolves to <c>-1</c> (or is dropped), never to a same-named combatant.</summary>
public static class BattleLogSlots
{
    /// <summary>The entry's actor slot, or -1 when the entry carries no valid actor index for a battle of <paramref name="slotCount"/> combatants.</summary>
    public static int ActorSlot(BattleLogEntry entry, int slotCount)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry.ActorIndex is int index && index >= 0 && index < slotCount ? index : -1;
    }

    /// <summary>The entry's affected-combatant slots, in <see cref="BattleLogEntry.TargetIndexes"/> order (parallel to the Detail's per-target segments), dropping out-of-range indices. Empty when the entry carries no targets.</summary>
    public static IReadOnlyList<int> TargetSlots(BattleLogEntry entry, int slotCount)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.TargetIndexes is null)
        {
            return [];
        }

        List<int> slots = [];
        foreach (int index in entry.TargetIndexes)
        {
            if (index >= 0 && index < slotCount)
            {
                slots.Add(index);
            }
        }

        return slots;
    }

    /// <summary>The entry's first affected-combatant slot, or -1 when it carries no valid target.</summary>
    public static int FirstTargetSlot(BattleLogEntry entry, int slotCount)
    {
        IReadOnlyList<int> slots = TargetSlots(entry, slotCount);
        return slots.Count > 0 ? slots[0] : -1;
    }

    /// <summary>The affected-combatant slot for the <paramref name="segmentIndex"/>-th per-target Detail segment (0-based, in Detail order), or -1 when the entry carries no valid target at that position. Multi-target entries pair segment k with TargetIndexes[k].</summary>
    public static int TargetSlotForSegment(BattleLogEntry entry, int segmentIndex, int slotCount)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.TargetIndexes is null || segmentIndex < 0 || segmentIndex >= entry.TargetIndexes.Count)
        {
            return -1;
        }

        int index = entry.TargetIndexes[segmentIndex];
        return index >= 0 && index < slotCount ? index : -1;
    }

    /// <summary>The distinct actor slots that acted in <paramref name="round"/>, in first-appearance order — the "already acted" prefix of the turn-order timeline. Duplicate-named combatants stay distinct because resolution is by actor index; entries without identity are skipped.</summary>
    public static List<int> ActedSlots(IReadOnlyList<BattleLogEntry> entries, int round, int slotCount)
    {
        ArgumentNullException.ThrowIfNull(entries);
        List<int> acted = [];
        foreach (BattleLogEntry entry in entries)
        {
            if (entry.Round != round)
            {
                continue;
            }

            int slot = ActorSlot(entry, slotCount);
            if (slot >= 0 && !acted.Contains(slot))
            {
                acted.Add(slot);
            }
        }

        return acted;
    }
}
