using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Sts2AiTeammate;

public enum TeammateVotingMode
{
    FollowHuman = 0,
    AiIndependent = 1,
}

public enum TeammateCombatCoopMode
{
    /// <summary>AI plays cards naturally alongside the human (with CoopYield), and holds End Turn until the human ends turn.</summary>
    PlayTogether = 1,

    /// <summary>AI waits until the human ends their turn, then plays out its full turn.</summary>
    PlayerFirst = 2,
}

public sealed class TeammatePreferences
{
    public TeammateVotingMode VotingMode { get; set; } = TeammateVotingMode.FollowHuman;
    public TeammateCombatCoopMode CombatCoopMode { get; set; } = TeammateCombatCoopMode.PlayTogether;
    /// <summary>Seconds between AI actions, shared by all teammates.</summary>
    public static readonly float[] ActionGapPresets = { 0.10f, 0.25f, 0.45f, 0.80f, 1.50f, 2.50f, 5.00f };
    public const int DefaultActionGapPresetIndex = 4; // 1.5s

    public int ActionGapPresetIndex { get; set; } = DefaultActionGapPresetIndex;
    public bool Paused { get; set; }
    public Dictionary<int, string> CustomBotNames { get; set; } = new();

    public string? GetCustomBotName(int oneBasedSlot)
    {
        if (CustomBotNames != null && CustomBotNames.TryGetValue(oneBasedSlot, out string? raw))
        {
            string trimmed = raw.Trim();
            if (trimmed.Length > 0)
            {
                return trimmed;
            }
        }
        return null;
    }

    public void SetCustomBotName(int oneBasedSlot, string? name)
    {
        CustomBotNames ??= new Dictionary<int, string>();
        string trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            CustomBotNames.Remove(oneBasedSlot);
            return;
        }
        if (trimmed.Length > 24)
        {
            trimmed = trimmed[..24];
        }
        CustomBotNames[oneBasedSlot] = trimmed;
    }

    public float ActionDelaySeconds => ActionGapPresets[NormalizeActionGapPresetIndex(ActionGapPresetIndex)];

    public int ActionDelayMs => (int)MathF.Round(ActionDelaySeconds * 1000f);

    public void StepSpeed(int delta)
    {
        ActionGapPresetIndex = NormalizeActionGapPresetIndex(ActionGapPresetIndex + delta);
    }

    private static int NormalizeActionGapPresetIndex(int index)
    {
        int count = ActionGapPresets.Length;
        return ((index % count) + count) % count;
    }

    public void CycleSpeed() => StepSpeed(1);

    public void CycleVotingMode()
    {
        VotingMode = VotingMode == TeammateVotingMode.FollowHuman
            ? TeammateVotingMode.AiIndependent
            : TeammateVotingMode.FollowHuman;
    }

    public void CycleCombatCoopMode()
    {
        CombatCoopMode = CombatCoopMode == TeammateCombatCoopMode.PlayTogether
            ? TeammateCombatCoopMode.PlayerFirst
            : TeammateCombatCoopMode.PlayTogether;
    }

    public string ToJson()
    {
        return JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
    }

    public static TeammatePreferences FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new TeammatePreferences();
        }
        try
        {
            var prefs = JsonSerializer.Deserialize<TeammatePreferences>(json);
            if (prefs == null)
            {
                return new TeammatePreferences();
            }
            prefs.ActionGapPresetIndex = NormalizeActionGapPresetIndex(prefs.ActionGapPresetIndex);
            prefs.CustomBotNames ??= new Dictionary<int, string>();
            if (!Enum.IsDefined(prefs.VotingMode))
            {
                prefs.VotingMode = TeammateVotingMode.FollowHuman;
            }
            if (!Enum.IsDefined(prefs.CombatCoopMode))
            {
                // Migrate legacy FreeConcurrent (0) or any unknown value cleanly to PlayTogether.
                prefs.CombatCoopMode = TeammateCombatCoopMode.PlayTogether;
            }
            return prefs;
        }
        catch
        {
            return new TeammatePreferences();
        }
    }
}
