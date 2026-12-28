using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading.Tasks;
using Godot;
using HarmonyLib;

namespace Sts2AiTeammate;

/// <summary>
/// Zero-dependency runtime compatibility bridge for the QuickSL multiplayer fast Save &amp; Load mod
/// (Steam Workshop 3747539544).
///
/// When QuickSL is installed, its host-side multiplayer flow creates:
///   1. QuickSL.Core.HostVoteState (confirmation vote barrier)
///   2. QuickSL.Core.HostLoadBarrierState (save receipt, load-ready, and setup-ready barriers)
///
/// Virtual AI teammates live in-process on the Host and cannot send QuickSL client network packets.
/// Postfixing these two constructors auto-approves and auto-readies all virtual AI bot peer IDs
/// while preserving normal waiting/voting for any real human remote clients in hybrid lobbies.
/// </summary>
public static class QuickSlCompat
{
    private static bool _installed;
    private static PropertyInfo? _voteExpectedProp;
    private static PropertyInfo? _voteApprovedProp;
    private static PropertyInfo? _voteCompletionProp;
    private static PropertyInfo? _barrierExpectedProp;
    private static PropertyInfo? _barrierReadyProp;
    private static PropertyInfo? _barrierCompletionProp;

    public static bool TryInstall(Harmony harmony)
    {
        if (_installed)
        {
            return true;
        }

        Type? voteType = AccessTools.TypeByName("QuickSL.Core.HostVoteState");
        Type? barrierType = AccessTools.TypeByName("QuickSL.Core.HostLoadBarrierState");
        if (voteType == null || barrierType == null)
        {
            return false;
        }

        try
        {
            _voteExpectedProp = voteType.GetProperty("ExpectedVotes", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            _voteApprovedProp = voteType.GetProperty("ApprovedVotes", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            _voteCompletionProp = voteType.GetProperty("Completion", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            _barrierExpectedProp = barrierType.GetProperty("ExpectedPlayers", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            _barrierReadyProp = barrierType.GetProperty("ReadyPlayers", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            _barrierCompletionProp = barrierType.GetProperty("Completion", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);

            int patched = 0;
            foreach (ConstructorInfo ctor in voteType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                harmony.Patch(ctor, postfix: new HarmonyMethod(typeof(QuickSlCompat), nameof(HostVoteStateCtorPostfix)));
                patched++;
            }
            foreach (ConstructorInfo ctor in barrierType.GetConstructors(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
            {
                harmony.Patch(ctor, postfix: new HarmonyMethod(typeof(QuickSlCompat), nameof(HostLoadBarrierStateCtorPostfix)));
                patched++;
            }

            if (patched > 0)
            {
                _installed = true;
                GD.Print($"[Sts2AiTeammate] QuickSL compatibility active ({patched} barrier hook(s) installed).");
                return true;
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[Sts2AiTeammate] QuickSL compatibility setup failed: {ex.Message}");
        }

        return false;
    }

    private static void HostVoteStateCtorPostfix(object __instance)
    {
        try
        {
            if (_voteExpectedProp?.GetValue(__instance) is not HashSet<ulong> expected
                || _voteApprovedProp?.GetValue(__instance) is not HashSet<ulong> approved)
            {
                return;
            }

            int autoApproved = 0;
            foreach (ulong peerId in expected)
            {
                if (AiBotIds.IsBotId(peerId) && approved.Add(peerId))
                {
                    autoApproved++;
                }
            }

            if (autoApproved > 0 && expected.Count > 0 && approved.Count >= expected.Count)
            {
                if (_voteCompletionProp?.GetValue(__instance) is TaskCompletionSource<bool> tcs)
                {
                    tcs.TrySetResult(true);
                }
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[Sts2AiTeammate] QuickSL vote auto-approve error: {ex.Message}");
        }
    }

    private static void HostLoadBarrierStateCtorPostfix(object __instance)
    {
        try
        {
            if (_barrierExpectedProp?.GetValue(__instance) is not HashSet<ulong> expected
                || _barrierReadyProp?.GetValue(__instance) is not HashSet<ulong> ready)
            {
                return;
            }

            int autoReadied = 0;
            foreach (ulong peerId in expected)
            {
                if (AiBotIds.IsBotId(peerId) && ready.Add(peerId))
                {
                    autoReadied++;
                }
            }

            if (autoReadied > 0 && expected.Count > 0 && ready.Count >= expected.Count)
            {
                if (_barrierCompletionProp?.GetValue(__instance) is TaskCompletionSource<bool> tcs)
                {
                    tcs.TrySetResult(true);
                }
            }
        }
        catch (Exception ex)
        {
            GD.PrintErr($"[Sts2AiTeammate] QuickSL barrier auto-ready error: {ex.Message}");
        }
    }
}
