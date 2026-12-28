using System;
using System.Collections.Generic;
using Godot;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Modding;
using Sts2Rl.Inference;

namespace Sts2AiTeammate;

/// <summary>
/// Follows the game's active language and loads matching TeammateStrings from data/i18n/{lang}.json
/// through MegaCrit's official ModStorage API (matching Sts2AiAutoPlay's 10 supported locales).
/// </summary>
public static class TeammateLocalization
{
    private static readonly Dictionary<string, TeammateStrings> Cache = new(StringComparer.Ordinal);

    public static TeammateStrings Current => For(DetectGameLanguage());

    public static string DetectGameLanguage()
    {
        string? lang = null;
        try
        {
            lang = LocManager.Instance?.Language;
        }
        catch { }

        if (string.IsNullOrWhiteSpace(lang))
        {
            try
            {
                lang = TranslationServer.GetLocale();
            }
            catch { }
        }

        return HudStrings.NormalizeLanguageCode(lang);
    }

    public static TeammateStrings For(string? language)
    {
        string code = HudStrings.NormalizeLanguageCode(language);
        if (Cache.TryGetValue(code, out TeammateStrings? cached))
        {
            return cached;
        }

        TeammateStrings? fallback = code == TeammateStrings.FallbackLanguage
            ? null
            : For(TeammateStrings.FallbackLanguage);

        string? json = null;
        try
        {
            ModStorage storage = ModStorage.For(AiTeammateMod.ModId);
            string path = $"data/i18n/{code}.json";
            if (storage.ModFolderFileExists(path))
            {
                json = storage.ReadModFolderText(path);
            }
        }
        catch { }

        return Cache[code] = new TeammateStrings(json, fallback);
    }
}
