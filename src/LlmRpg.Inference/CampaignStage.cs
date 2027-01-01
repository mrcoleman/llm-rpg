namespace LlmRpg.Inference;

// Derived deterministically from the story arc + world quest entries.
// Consumed by the context builder (<story> block) and the dialog system
// prompt (stage stance clause) so model tone tracks the same state.

/// <summary>
/// The campaign's current story stage — the dialogue-conditioning view of
/// progress through the story chapters.
/// </summary>
public enum CampaignStage
{
    /// <summary>Fresh campaign / no completed chapters: the unknown guild company has just answered the Ruler's call.</summary>
    Opening,

    /// <summary>Early chapters completed: the party is still proving itself and learning what has happened.</summary>
    Early,

    /// <summary>Later middle chapters: the party are known heroes whose deeds have solved several chapters.</summary>
    Late,

    /// <summary>The final chapter is current: proven heroes who need pointing toward the final conflict.</summary>
    Final,

    /// <summary>All story chapters are completed: the company are the realm's heroes.</summary>
    Complete,
}
