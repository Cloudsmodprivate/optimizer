using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using Microsoft.Extensions.Logging;

namespace CloudModz.Gaming.GameMode;

public sealed record GameModeReport(bool Active, int Applied, int Failed, string Message);

public interface IGameModeService
{
    bool IsActive { get; }

    IReadOnlyList<string> ActiveTweaks { get; }

    Task<GameModeReport> ActivateAsync(CancellationToken ct);

    Task<GameModeReport> DeactivateAsync(CancellationToken ct);
}

/// <summary>
/// Modo Juego: activa únicamente los ajustes del perfil Gaming que sean compatibles con
/// el equipo, recordando exactamente cuáles se aplicaron para poder deshacerlos.
/// </summary>
public sealed class GameModeService : IGameModeService
{
    private readonly ITweakEngine _engine;
    private readonly ILogger<GameModeService> _logger;
    private readonly List<string> _applied = [];

    public GameModeService(ITweakEngine engine, ILogger<GameModeService> logger)
    {
        _engine = engine;
        _logger = logger;
    }

    public bool IsActive { get; private set; }

    public IReadOnlyList<string> ActiveTweaks => _applied;

    public async Task<GameModeReport> ActivateAsync(CancellationToken ct)
    {
        if (IsActive)
        {
            return new GameModeReport(true, _applied.Count, 0, "El Modo Juego ya estaba activo.");
        }

        var statuses = await _engine.GetAllStatusesAsync(ct);

        var pending = statuses
            .Where(s => s.Definition.Profiles.Contains(TweakProfile.Gaming))
            .Where(s => s.IsCompatible)
            .Where(s => s.State != ApplyState.Applied)
            .Select(s => s.Definition.Id)
            .ToList();

        var applied = 0;
        var failed = 0;

        foreach (var id in pending)
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var report = await _engine.ApplyAsync(id, ct);
                if (report.Success)
                {
                    applied++;
                    _applied.Add(id);
                }
                else
                {
                    failed++;
                }
            }
            catch (Exception ex)
            {
                failed++;
                _logger.LogWarning(ex, "Modo Juego: fallo al aplicar {Tweak}", id);
            }
        }

        IsActive = true;
        var message = applied == 0 && failed == 0
            ? "Los ajustes de juego ya estaban aplicados."
            : $"Modo Juego activo: {applied} aplicados, {failed} con error.";

        _logger.LogInformation("Modo Juego activado. Aplicados: {Applied}. Errores: {Failed}.", applied, failed);
        return new GameModeReport(true, applied, failed, message);
    }

    public async Task<GameModeReport> DeactivateAsync(CancellationToken ct)
    {
        if (!IsActive)
        {
            return new GameModeReport(false, 0, 0, "El Modo Juego no estaba activo.");
        }

        var restored = 0;
        var failed = 0;

        foreach (var id in _applied.ToList())
        {
            ct.ThrowIfCancellationRequested();

            try
            {
                var report = await _engine.RevertAsync(id, ct);
                if (report.Success) restored++;
                else failed++;
            }
            catch (Exception ex)
            {
                failed++;
                _logger.LogWarning(ex, "Modo Juego: fallo al revertir {Tweak}", id);
            }
        }

        _applied.Clear();
        IsActive = false;

        _logger.LogInformation("Modo Juego desactivado. Restaurados: {Restored}. Errores: {Failed}.", restored, failed);
        return new GameModeReport(false, restored, failed, $"Modo Juego desactivado: {restored} restaurados, {failed} con error.");
    }
}
