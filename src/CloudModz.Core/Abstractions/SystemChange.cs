namespace CloudModz.Core.Abstractions;

/// <summary>Estado previo serializado de un cambio, suficiente para revertirlo.</summary>
public sealed record ChangeSnapshot(string ChangeId, string StateJson);

public readonly record struct ChangeOutcome(bool Success, string Message, string? Detail = null)
{
    public static ChangeOutcome Ok(string message, string? detail = null) => new(true, message, detail);
    public static ChangeOutcome Failed(string message, string? detail = null) => new(false, message, detail);
}

/// <summary>
/// Una mutación atómica y reversible sobre el sistema.
/// Implementaciones: registro, servicios, energía, tareas programadas, bcdedit.
/// </summary>
public abstract class SystemChange
{
    public abstract string Id { get; }
    public abstract string Title { get; }
    public virtual bool RequiresElevation => true;

    /// <summary>Un cleanup destructivo no es reversible; la UI debe avisarlo.</summary>
    public virtual bool IsReversible => true;

    /// <summary>Lee el estado actual y produce la información necesaria para revertir.</summary>
    public abstract Task<ChangeSnapshot> CaptureAsync(CancellationToken ct);

    /// <summary>Aplica el cambio y verifica que quedó escrito.</summary>
    public abstract Task<ChangeOutcome> ApplyAsync(ChangeSnapshot prior, CancellationToken ct);

    /// <summary>Restaura el estado capturado. Idempotente.</summary>
    public abstract Task<ChangeOutcome> RevertAsync(ChangeSnapshot prior, CancellationToken ct);

    /// <summary>null cuando el estado no puede determinarse (permisos, servicio ausente).</summary>
    public abstract Task<bool?> IsAppliedAsync(CancellationToken ct);

    /// <summary>Descripción legible del valor actual, para el preflight previo al usuario.</summary>
    public virtual Task<string> DescribeCurrentAsync(CancellationToken ct) => Task.FromResult("(estado no expuesto)");
}
