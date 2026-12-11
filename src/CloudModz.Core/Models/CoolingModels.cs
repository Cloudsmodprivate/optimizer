namespace CloudModz.Core.Models;

/// <summary>Forma real en la que el sistema expone un ventilador. No se inventa control.</summary>
public enum FanControlKind
{
    Unknown = 0,
    ReadOnly = 1,
    Pwm = 2,
    Dc = 3,
    Usb = 4,
    Ec = 5
}

public enum CoolingProfile
{
    Silent = 0,
    Normal = 1,
    Performance = 2,
    Gaming = 3,
    MaxCooling = 4,
    Custom = 5
}

public sealed record TemperatureReading(
    string Zone,
    DetectedValue<double> Celsius,
    string Source,
    bool IsCriticalSensor = false);

public sealed record FanReading(
    string Id,
    string Name,
    FanControlKind Control,
    DetectedValue<int> Rpm,
    DetectedValue<int> Percent,
    string Note);

public sealed record CoolingDevice(
    string Id,
    string Name,
    string Vendor,
    FanControlKind Control,
    DetectedValue<int> FanCount,
    DetectedValue<double> TemperatureCelsius,
    string? Limitation);

public sealed record CoolingSnapshot(
    IReadOnlyList<TemperatureReading> Temperatures,
    IReadOnlyList<FanReading> Fans,
    IReadOnlyList<CoolingDevice> Devices,
    bool CanControl,
    string CapabilitySummary,
    string? Limitation,
    DateTimeOffset CapturedAt)
{
    public static CoolingSnapshot Empty(string reason) => new(
        [], [], [], false, "Solo lectura: el hardware no expone control seguro.", reason, DateTimeOffset.Now);
}

public sealed record FanCurvePoint(int TemperatureC, int Percent);

/// <summary>
/// Curva de ventilación con límites de seguridad. No admite 0 % ni temperaturas fuera
/// de rango: un ventilador detenido no es una optimización, es un riesgo térmico.
/// </summary>
public sealed class FanCurve
{
    public const int MinPercent = 20;
    public const int MaxPercent = 100;
    public const int MinTemperatureC = 20;
    public const int MaxTemperatureC = 95;
    public const int WatchdogTemperatureC = 90;

    private readonly List<FanCurvePoint> _points;

    public FanCurve(IEnumerable<FanCurvePoint> points)
    {
        _points = Normalize(points);
    }

    public IReadOnlyList<FanCurvePoint> Points => _points;

    public int Evaluate(int temperatureC)
    {
        if (_points.Count == 0) return 50;
        if (temperatureC <= _points[0].TemperatureC) return _points[0].Percent;

        for (var i = 1; i < _points.Count; i++)
        {
            var previous = _points[i - 1];
            var current = _points[i];
            if (temperatureC > current.TemperatureC) continue;

            var span = current.TemperatureC - previous.TemperatureC;
            if (span <= 0) return current.Percent;

            var ratio = (double)(temperatureC - previous.TemperatureC) / span;
            return (int)Math.Round(previous.Percent + (current.Percent - previous.Percent) * ratio);
        }

        return _points[^1].Percent;
    }

    public FanCurve WithPoint(int temperatureC, int percent)
    {
        var copy = _points.Where(p => p.TemperatureC != temperatureC).ToList();
        copy.Add(new FanCurvePoint(temperatureC, percent));
        return new FanCurve(copy);
    }

    public FanCurve WithoutPoint(int temperatureC)
    {
        if (_points.Count <= 2) return new FanCurve(_points);
        return new FanCurve(_points.Where(p => p.TemperatureC != temperatureC));
    }

    public static IReadOnlyList<FanCurvePoint> DefaultPoints(CoolingProfile profile) => profile switch
    {
        CoolingProfile.Silent =>
        [
            new(45, 30), new(55, 35), new(65, 45), new(75, 60), new(82, 80)
        ],
        CoolingProfile.Performance =>
        [
            new(35, 35), new(45, 45), new(55, 60), new(65, 75), new(75, 90), new(82, 100)
        ],
        CoolingProfile.Gaming =>
        [
            new(40, 40), new(50, 55), new(60, 70), new(70, 85), new(78, 95), new(84, 100)
        ],
        CoolingProfile.MaxCooling =>
        [
            new(30, 60), new(40, 75), new(50, 90), new(60, 100)
        ],
        _ =>
        [
            new(40, 30), new(50, 40), new(60, 50), new(70, 65), new(80, 85), new(85, 100)
        ]
    };

    public static FanCurve Default(CoolingProfile profile) => new(DefaultPoints(profile));

    private static List<FanCurvePoint> Normalize(IEnumerable<FanCurvePoint> points)
    {
        var clean = points
            .Select(p => new FanCurvePoint(
                Math.Clamp(p.TemperatureC, MinTemperatureC, MaxTemperatureC),
                Math.Clamp(p.Percent, MinPercent, MaxPercent)))
            .GroupBy(p => p.TemperatureC)
            .Select(g => g.Last())
            .OrderBy(p => p.TemperatureC)
            .ToList();

        if (clean.Count < 2)
        {
            clean = DefaultPoints(CoolingProfile.Normal).ToList();
        }

        // La curva debe ser monótona: nunca bajar el porcentaje al subir la temperatura.
        for (var i = 1; i < clean.Count; i++)
        {
            if (clean[i].Percent < clean[i - 1].Percent)
            {
                clean[i] = clean[i] with { Percent = clean[i - 1].Percent };
            }
        }

        return clean;
    }

    public static string Label(CoolingProfile profile) => profile switch
    {
        CoolingProfile.Silent => "SILENCIOSO",
        CoolingProfile.Normal => "NORMAL",
        CoolingProfile.Performance => "RENDIMIENTO",
        CoolingProfile.Gaming => "GAMING",
        CoolingProfile.MaxCooling => "MÁXIMA REFRIGERACIÓN",
        _ => "PERSONALIZADO"
    };
}

public sealed record CoolingApplyResult(bool Success, string Message, CoolingSnapshot Snapshot);
