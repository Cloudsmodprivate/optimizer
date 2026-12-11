using System.Windows;
using CloudModz.App.Views;
using CloudModz.Core.Models;
using CloudModz.Infrastructure.Persistence;

namespace CloudModz.App.Services;

/// <summary>
/// Único punto por el que pasa una confirmación de cambios. Los ajustes de riesgo alto
/// o crítico se confirman siempre, aunque el usuario haya elegido no volver a preguntar.
/// </summary>
public sealed class ConfirmationService
{
    private readonly UserSettingsStore _store;
    private readonly UserSettings _settings;

    public ConfirmationService(UserSettingsStore store)
    {
        _store = store;
        _settings = store.Load();
    }

    public UserSettings Settings => _settings;

    public bool SkipApplyConfirmation => _settings.SkipApplyConfirmation;

    public void SetSkipApplyConfirmation(bool skip)
    {
        if (_settings.SkipApplyConfirmation == skip) return;
        _settings.SkipApplyConfirmation = skip;
        _store.Save(_settings);
    }

    /// <summary>Riesgo alto o crítico siempre pregunta, aunque esté activado "no volver a preguntar".</summary>
    public static bool ShouldPrompt(bool skipConfirmation, bool hasExplicitRisk)
        => hasExplicitRisk || !skipConfirmation;

    public bool ConfirmApply(IReadOnlyList<TweakDefinition> tweaks, string detail)
    {
        if (tweaks.Count == 0) return false;

        var high = tweaks.Any(t => t.RequiresExplicitConfirmation);
        if (!ShouldPrompt(_settings.SkipApplyConfirmation, high)) return true;

        var items = tweaks.Select(ToItem).ToList();
        var headline = tweaks.Count == 1
            ? "Se va a aplicar un ajuste"
            : $"Se van a aplicar {tweaks.Count} ajustes";

        var result = ConfirmationWindow.Show(Application.Current?.MainWindow, headline, items, detail,
            high, allowSkip: !high, skipDefault: _settings.SkipApplyConfirmation);

        if (!result.Confirmed) return false;
        if (result.Skip && !high) SetSkipApplyConfirmation(true);
        return true;
    }

    public bool ConfirmRevert(IReadOnlyList<TweakDefinition> tweaks, string detail)
    {
        if (tweaks.Count == 0) return false;

        var items = tweaks.Select(ToItem).ToList();
        var headline = tweaks.Count == 1
            ? "Se va a deshacer un ajuste"
            : $"Se van a deshacer {tweaks.Count} ajustes";

        var result = ConfirmationWindow.Show(Application.Current?.MainWindow, headline, items, detail,
            highRisk: false, allowSkip: false, skipDefault: false);

        return result.Confirmed;
    }

    /// <summary>Confirmación de restauración sin catálogo de por medio (historial y deshacer todo).</summary>
    public bool ConfirmRevert(string detail)
    {
        var result = ConfirmationWindow.Show(Application.Current?.MainWindow,
            "Se va a deshacer un cambio", [], detail, highRisk: false, allowSkip: false, skipDefault: false);

        return result.Confirmed;
    }

    private static ConfirmationItem ToItem(TweakDefinition tweak) =>
        new(tweak.Name, tweak.Description, tweak.RiskLabel, tweak.Risk.ToString(), tweak.RequiresRestart);
}
