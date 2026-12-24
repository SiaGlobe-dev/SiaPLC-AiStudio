/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
using System.Text.Json.Nodes;
using SiaPLC.AiStudio.Models;

namespace SiaPLC.AiStudio.Codegen;

/// <summary>
/// Реестр декларативных профилей кодогенерации. Новый профиль добавляется
/// рядом с паспортом, а не веткой по id проекта в универсальном генераторе.
/// </summary>
public static class CodegenProfileRegistry
{
    private static readonly IProjectCodegenProfile[] Profiles =
    {
        new BlockComposerProjectGenerator(),
        new EffectsStripProjectGenerator()
    };

    public static IProjectCodegenProfile? Match(JsonNode? ir, PassportCatalog catalog)
    {
        // Явный profile из IR важнее автоматического совпадения по паспорту:
        // комбинированное устройство может содержать блок ленты, но собираться
        // общим BlockComposer, а не профилем одной ленты.
        var explicitKey = ir?["codegen"]?["profile"]?.GetValue<string>();
        if (!string.IsNullOrWhiteSpace(explicitKey))
        {
            var explicitProfile = Profiles.FirstOrDefault(
                profile => string.Equals(profile.Key, explicitKey, StringComparison.OrdinalIgnoreCase));
            if (explicitProfile is not null)
            {
                return explicitProfile;
            }
        }

        foreach (var profile in Profiles)
        {
            if (profile.Matches(ir, catalog))
            {
                return profile;
            }
        }

        return null;
    }

    public static IReadOnlyList<string> Keys =>
        Profiles.Select(profile => profile.Key).ToArray();
}
