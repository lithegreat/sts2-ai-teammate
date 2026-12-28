using System;

namespace Sts2AiTeammate;

/// <summary>
/// Reserved peer ID namespace for in-process virtual AI teammates.
/// Disjoint from ENet local IDs (1, 1000..1003) and SteamID64 values (0x01100001...).
/// </summary>
public static class AiBotIds
{
    public const ulong BaseId = 0x4149_0000_0000_0001UL; // "AI" prefix + 1-based slot
    public const ulong MaxId = 0x4149_0000_0000_000FUL;
    public const int MaxBots = 3;

    public static bool IsBotId(ulong netId) => netId >= BaseId && netId <= MaxId;

    public static ulong ForSlot(int oneBasedSlot)
    {
        if (oneBasedSlot < 1 || oneBasedSlot > 15)
        {
            throw new ArgumentOutOfRangeException(nameof(oneBasedSlot), oneBasedSlot, "Bot slot must be in 1..15.");
        }
        return BaseId + (ulong)(oneBasedSlot - 1);
    }

    public static int SlotNumber(ulong botId)
    {
        if (!IsBotId(botId))
        {
            return -1;
        }
        return (int)(botId - BaseId) + 1;
    }

    public static string FormatName(ulong botId, string? characterShortName, bool chinese)
    {
        int slot = SlotNumber(botId);
        if (slot < 1)
        {
            return chinese ? "AI 队友" : "AI Bot";
        }
        string prefix = chinese ? $"AI 队友 {slot}" : $"AI Bot {slot}";
        if (string.IsNullOrWhiteSpace(characterShortName))
        {
            return prefix;
        }
        return $"{prefix} ({characterShortName})";
    }
}
