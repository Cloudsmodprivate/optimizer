using System.Globalization;
using System.Text.Json;
using CloudModz.Core.Abstractions;
using Microsoft.Win32;

namespace CloudModz.Infrastructure.Registry;

/// <summary>
/// Cambio de un valor de registro. <c>Target</c> null significa eliminar el valor.
/// Captura existencia, tipo y datos previos para una reversión exacta.
/// </summary>
public sealed class RegistryValueChange : SystemChange
{
    private sealed record State(string SubKey, string? ValueName, bool Exists, string? Kind, string? Data);

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly RegistryHive _hive;
    private readonly string _subKey;
    private readonly string? _valueName;
    private readonly RegistryValueKind _kind;
    private readonly object? _target;
    private readonly RegistryView _view;

    public RegistryValueChange(
        RegistryHive hive,
        string subKey,
        string? valueName,
        RegistryValueKind kind,
        object? target,
        RegistryView view = RegistryView.Registry64)
    {
        _hive = hive;
        _subKey = subKey;
        _valueName = valueName;
        _kind = kind;
        _target = target;
        _view = view;
    }

    public override string Id => $"{_hive}:{_subKey}\\{_valueName ?? "(Default)"}";

    public override string Title => _target is null
        ? $"Eliminar {_valueName ?? "valor predeterminado"}"
        : $"Establecer {_valueName ?? "valor predeterminado"} = {_target}";

    public override bool RequiresElevation => _hive != RegistryHive.CurrentUser;

    public static RegistryValueChange Dword(RegistryHive hive, string subKey, string name, int value) =>
        new(hive, subKey, name, RegistryValueKind.DWord, value);

    public static RegistryValueChange String(RegistryHive hive, string subKey, string name, string value) =>
        new(hive, subKey, name, RegistryValueKind.String, value);

    public static RegistryValueChange Delete(RegistryHive hive, string subKey, string name) =>
        new(hive, subKey, name, RegistryValueKind.Unknown, null);

    public override Task<ChangeSnapshot> CaptureAsync(CancellationToken ct)
    {
        var (exists, kind, data) = ReadCurrent();
        var state = new State(_subKey, _valueName, exists, kind.ToString(), data);
        return Task.FromResult(new ChangeSnapshot(Id, JsonSerializer.Serialize(state, JsonOptions)));
    }

    public override Task<ChangeOutcome> ApplyAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(_hive, _view);
            using var key = baseKey.CreateSubKey(_subKey, writable: true);
            if (key is null)
            {
                return Task.FromResult(ChangeOutcome.Failed($"No se pudo abrir la clave {_hive}\\{_subKey}."));
            }

            if (_target is null)
            {
                key.DeleteValue(_valueName ?? string.Empty, throwOnMissingValue: false);
            }
            else
            {
                key.SetValue(_valueName ?? string.Empty, _target, _kind);
            }

            var (exists, kind, data) = ReadCurrent();
            var expected = _target is null ? (false, (string?)null, (string?)null) : (true, KindName(_kind), Encode(_kind, _target));
            if (exists != expected.Item1 || (exists && (KindNameOf(kind) != expected.Item2 || data != expected.Item3)))
            {
                return Task.FromResult(ChangeOutcome.Failed(
                    "El valor no quedó con el contenido esperado tras la escritura.",
                    $"actual: exists={exists} kind={kind} data={data}"));
            }

            return Task.FromResult(ChangeOutcome.Ok(_target is null ? "Valor eliminado." : "Valor escrito y verificado."));
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult(ChangeOutcome.Failed("Permisos insuficientes. Se requiere administrador."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ChangeOutcome.Failed("No se pudo escribir el valor de registro.", ex.Message));
        }
    }

    public override Task<ChangeOutcome> RevertAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        try
        {
            var state = JsonSerializer.Deserialize<State>(prior.StateJson, JsonOptions);
            if (state is null) return Task.FromResult(ChangeOutcome.Failed("Respaldo ilegible."));

            using var baseKey = RegistryKey.OpenBaseKey(_hive, _view);
            using var key = baseKey.CreateSubKey(_subKey, writable: true);
            if (key is null) return Task.FromResult(ChangeOutcome.Failed("No se pudo abrir la clave para revertir."));

            var name = _valueName ?? string.Empty;
            if (state.Exists)
            {
                var kind = ParseKind(state.Kind);
                key.SetValue(name, Decode(kind, state.Data)!, kind);
            }
            else
            {
                key.DeleteValue(name, throwOnMissingValue: false);
            }

            return Task.FromResult(ChangeOutcome.Ok("Estado anterior restaurado."));
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult(ChangeOutcome.Failed("Permisos insuficientes para revertir."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ChangeOutcome.Failed("No se pudo revertir el valor de registro.", ex.Message));
        }
    }

    public override Task<bool?> IsAppliedAsync(CancellationToken ct)
    {
        try
        {
            var (exists, kind, data) = ReadCurrent();
            if (_target is null) return Task.FromResult<bool?>(!exists);
            var expected = Encode(_kind, _target);
            return Task.FromResult<bool?>(exists && kind == _kind && data == expected);
        }
        catch
        {
            return Task.FromResult<bool?>(null);
        }
    }

    public override Task<string> DescribeCurrentAsync(CancellationToken ct)
    {
        try
        {
            var (exists, kind, data) = ReadCurrent();
            if (!exists) return Task.FromResult("(no existe)");
            return Task.FromResult($"{data} [{kind}]");
        }
        catch
        {
            return Task.FromResult("(sin acceso)");
        }
    }

    private (bool Exists, RegistryValueKind Kind, string? Data) ReadCurrent()
    {
        using var baseKey = RegistryKey.OpenBaseKey(_hive, _view);
        using var key = baseKey.OpenSubKey(_subKey, writable: false);
        if (key is null) return (false, RegistryValueKind.Unknown, null);

        var name = _valueName ?? string.Empty;
        var names = key.GetValueNames();
        if (!names.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            return (false, RegistryValueKind.Unknown, null);
        }

        var kind = key.GetValueKind(name);
        var value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        return (true, kind, Encode(kind, value));
    }

    private static string KindName(RegistryValueKind kind) => kind.ToString();
    private static string? KindNameOf(RegistryValueKind kind) => kind == RegistryValueKind.Unknown ? null : KindName(kind);

    private static RegistryValueKind ParseKind(string? name) =>
        Enum.TryParse<RegistryValueKind>(name, ignoreCase: true, out var kind) ? kind : RegistryValueKind.String;

    internal static string? Encode(RegistryValueKind kind, object? value) => value switch
    {
        null => null,
        _ => kind switch
        {
            RegistryValueKind.DWord or RegistryValueKind.QWord => Convert.ToInt64(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            RegistryValueKind.Binary => Convert.ToBase64String((byte[])value),
            RegistryValueKind.MultiString => JsonSerializer.Serialize((string[])value),
            _ => value.ToString()
        }
    };

    internal static object? Decode(RegistryValueKind kind, string? data)
    {
        if (data is null) return null;
        return kind switch
        {
            RegistryValueKind.DWord => (int)long.Parse(data, CultureInfo.InvariantCulture),
            RegistryValueKind.QWord => long.Parse(data, CultureInfo.InvariantCulture),
            RegistryValueKind.Binary => Convert.FromBase64String(data),
            RegistryValueKind.MultiString => JsonSerializer.Deserialize<string[]>(data) ?? [],
            _ => data
        };
    }
}
