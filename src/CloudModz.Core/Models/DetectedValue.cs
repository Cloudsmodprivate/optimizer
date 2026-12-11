namespace CloudModz.Core.Models;

/// <summary>
/// Envuelve un dato de hardware para dejar explícito si se leyó, se estimó
/// o no está disponible. La UI nunca debe presentar un valor estimado como detectado.
/// </summary>
public sealed record DetectedValue<T>
{
    public T? Value { get; init; }
    public ValueSource Source { get; init; } = ValueSource.Unavailable;
    public string? Note { get; init; }

    public bool HasValue => Source != ValueSource.Unavailable;

    public static DetectedValue<T> Detected(T value) => new() { Value = value, Source = ValueSource.Detected };
    public static DetectedValue<T> Estimated(T value, string note) => new() { Value = value, Source = ValueSource.Estimated, Note = note };
    public static DetectedValue<T> Unavailable(string reason) => new() { Source = ValueSource.Unavailable, Note = reason };

    public string Display => Source switch
    {
        ValueSource.Detected => Value?.ToString() ?? "-",
        ValueSource.Estimated => $"{Value} (estimado)",
        _ => "No disponible"
    };
}
