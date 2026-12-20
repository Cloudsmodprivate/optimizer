using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;

namespace CloudModz.App.Services;

/// <summary>
/// Envuelve el motor real de optimizaciones para impedir aplicar ajustes deshabilitados por el
/// servidor y reportar el resultado de cada aplicación, error o reversión al registro del backend.
/// </summary>
public sealed class ReportingTweakEngine : ITweakEngine
{
    private readonly ITweakEngine _inner;

    public ReportingTweakEngine(ITweakEngine inner)
    {
        _inner = inner;
    }

    public IReadOnlyList<TweakDefinition> Catalog => _inner.Catalog;

    public Task<TweakStatus> GetStatusAsync(string tweakId, CancellationToken ct) => _inner.GetStatusAsync(tweakId, ct);

    public Task<IReadOnlyList<TweakStatus>> GetAllStatusesAsync(CancellationToken ct) => _inner.GetAllStatusesAsync(ct);

    public Task<PreflightReport> PreflightAsync(string tweakId, CancellationToken ct) => _inner.PreflightAsync(tweakId, ct);

    public async Task<ApplyReport> ApplyAsync(string tweakId, CancellationToken ct)
    {
        if (ServerContentState.IsDisabled(tweakId))
        {
            return new ApplyReport(tweakId, false, string.Empty, [], "Esta optimización está desactivada por el servidor.", false);
        }

        try
        {
            var report = await _inner.ApplyAsync(tweakId, ct).ConfigureAwait(false);
            _ = ServerContentState.ReportAsync(tweakId, report.Success ? "success" : "error");
            return report;
        }
        catch
        {
            _ = ServerContentState.ReportAsync(tweakId, "error");
            throw;
        }
    }

    public async Task<ApplyReport> RevertAsync(string tweakId, CancellationToken ct)
    {
        try
        {
            var report = await _inner.RevertAsync(tweakId, ct).ConfigureAwait(false);
            _ = ServerContentState.ReportAsync(tweakId, report.Success ? "rollback" : "error");
            return report;
        }
        catch
        {
            _ = ServerContentState.ReportAsync(tweakId, "error");
            throw;
        }
    }

    public async Task<ProfileReport> ApplyProfileAsync(TweakProfile profile, IProgress<TweakProgress>? progress, CancellationToken ct)
    {
        var targets = Catalog
            .Where(t => t.Profiles.Contains(profile))
            .OrderBy(t => t.Risk)
            .ThenBy(t => t.Category)
            .ToList();

        var results = new List<ApplyReport>(targets.Count);
        var skipped = 0;

        for (var i = 0; i < targets.Count; i++)
        {
            var tweak = targets[i];
            ct.ThrowIfCancellationRequested();
            progress?.Report(new TweakProgress(i + 1, targets.Count, tweak.Name, "Aplicando"));

            if (tweak.RequiresExplicitConfirmation && profile != TweakProfile.Performance)
            {
                skipped++;
                continue;
            }

            if (ServerContentState.IsDisabled(tweak.Id))
            {
                skipped++;
                continue;
            }

            var preflight = await _inner.PreflightAsync(tweak.Id, ct).ConfigureAwait(false);
            if (!preflight.CanApply)
            {
                skipped++;
                continue;
            }

            var status = await _inner.GetStatusAsync(tweak.Id, ct).ConfigureAwait(false);
            if (status.State == ApplyState.Applied)
            {
                skipped++;
                continue;
            }

            try
            {
                var report = await _inner.ApplyAsync(tweak.Id, ct).ConfigureAwait(false);
                _ = ServerContentState.ReportAsync(tweak.Id, report.Success ? "success" : "error");
                results.Add(report);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var failure = new ApplyReport(tweak.Id, false, string.Empty, [], "Error: " + ex.Message, false);
                _ = ServerContentState.ReportAsync(tweak.Id, "error");
                results.Add(failure);
            }
        }

        progress?.Report(new TweakProgress(targets.Count, targets.Count, "Completado", "Verificando"));

        return new ProfileReport(
            profile,
            results,
            results.Count(r => r.Success),
            results.Count(r => !r.Success),
            skipped,
            results.Any(r => r.Success && r.RestartRequired));
    }
}
