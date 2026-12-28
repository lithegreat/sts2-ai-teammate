using System;
using System.Collections.Generic;
using System.Text.Json;
using Sts2Rl.Inference;

namespace Sts2AiTeammate;

public enum TeammateVotingMode
{
    FollowHuman = 0,
    AiIndependent = 1,
}

public enum TeammateCombatCoopMode
{
    /// <summary>AI plays cards naturally alongside the human and ends its turn when done.</summary>
    FreeConcurrent = 0,

    /// <summary>AI plays cards naturally alongside the human, but waits for the human to press End Turn before ending its own turn.</summary>
    WaitHumanEndTurn = 1,

    /// <summary>AI waits until the human ends their turn, then plays out its full turn.</summary>
    WaitHumanFirst = 2,
}

public sealed class TeammatePreferences
{
    public TeammateVotingMode VotingMode { get; set; } = TeammateVotingMode.FollowHuman;
    public TeammateCombatCoopMode CombatCoopMode { get; set; } = TeammateCombatCoopMode.FreeConcurrent;
    public int SpeedPresetIndex { get; set; } = HudPreferences.DefaultDelayPresetIndex; // 0.45s matching Sts2AiAutoPlay
    public int OpacityPresetIndex { get; set; } = 0;
    public bool HudCollapsed { get; set; }
    public float HudX { get; set; } = -1f;
    public float HudY { get; set; } = -1f;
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

    public float IdleOpacity => HudPreferences.GetOpacityAlpha(OpacityPresetIndex);

    public float ActionDelaySeconds => HudPreferences.GetDelaySeconds(SpeedPresetIndex);

    public int ActionDelayMs => (int)MathF.Round(ActionDelaySeconds * 1000f);

    public void StepSpeed(int delta)
    {
        SpeedPresetIndex = HudPreferences.NormalizeDelayPresetIndex(SpeedPresetIndex + delta);
    }

    public void CycleSpeed() => StepSpeed(1);

    public void CycleOpacity()
    {
        OpacityPresetIndex = HudPreferences.NormalizeOpacityLevel(OpacityPresetIndex + 1);
    }

    public void CycleVotingMode()
    {
        VotingMode = VotingMode == TeammateVotingMode.FollowHuman
            ? TeammateVotingMode.AiIndependent
            : TeammateVotingMode.FollowHuman;
    }

    public void CycleCombatCoopMode()
    {
        CombatCoopMode = CombatCoopMode switch
        {
            TeammateCombatCoopMode.FreeConcurrent => TeammateCombatCoopMode.WaitHumanEndTurn,
            TeammateCombatCoopMode.WaitHumanEndTurn => TeammateCombatCoopMode.WaitHumanFirst,
            _ => TeammateCombatCoopMode.FreeConcurrent,
        };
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
            prefs.SpeedPresetIndex = HudPreferences.NormalizeDelayPresetIndex(prefs.SpeedPresetIndex);
            prefs.OpacityPresetIndex = HudPreferences.NormalizeOpacityLevel(prefs.OpacityPresetIndex);
            prefs.CustomBotNames ??= new Dictionary<int, string>();
            if (!Enum.IsDefined(prefs.VotingMode))
            {
                prefs.VotingMode = TeammateVotingMode.FollowHuman;
            }
            if (!Enum.IsDefined(prefs.CombatCoopMode))
            {
                prefs.CombatCoopMode = TeammateCombatCoopMode.FreeConcurrent;
            }
            return prefs;
        }
        catch
        {
            return new TeammatePreferences();
        }
    }
}
