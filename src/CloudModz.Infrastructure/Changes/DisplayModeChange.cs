using System.Runtime.InteropServices;
using System.Text.Json;
using CloudModz.Core.Abstractions;

namespace CloudModz.Infrastructure.Changes;

/// <summary>
/// Selecciona la frecuencia de refresco más alta soportada para la resolución actual.
/// Solo se aplican modos reportados por Windows: nunca se fuerza un modo no soportado.
/// </summary>
public sealed class DisplayModeChange : SystemChange
{
    private sealed record State(int Width, int Height, int Frequency, int BitsPerPixel);

    private const int EnumCurrentSettings = -1;
    private const int CdsUpdateRegistry = 0x00000001;
    private const int DispChangeSuccessful = 0;

    public override string Id => "display:max-refresh";
    public override string Title => "Establecer la frecuencia de refresco más alta soportada";
    public override bool RequiresElevation => false;

    public override Task<ChangeSnapshot> CaptureAsync(CancellationToken ct)
    {
        var mode = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
        if (!EnumDisplaySettings(null, EnumCurrentSettings, ref mode))
        {
            return Task.FromResult(new ChangeSnapshot(Id, "{}"));
        }

        var state = new State(mode.dmPelsWidth, mode.dmPelsHeight, mode.dmDisplayFrequency, mode.dmBitsPerPel);
        return Task.FromResult(new ChangeSnapshot(Id, JsonSerializer.Serialize(state)));
    }

    public override Task<ChangeOutcome> ApplyAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var current = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
        if (!EnumDisplaySettings(null, EnumCurrentSettings, ref current))
        {
            return Task.FromResult(ChangeOutcome.Failed("Windows no devolvió el modo de pantalla actual."));
        }

        var best = BestFrequency(current.dmPelsWidth, current.dmPelsHeight);
        if (best is null)
        {
            return Task.FromResult(ChangeOutcome.Failed("No se encontraron modos disponibles para la resolución actual."));
        }

        if (best.Value == current.dmDisplayFrequency)
        {
            return Task.FromResult(ChangeOutcome.Ok($"Ya estás en la frecuencia máxima soportada ({best.Value} Hz)."));
        }

        var devMode = new DevMode
        {
            dmSize = (short)Marshal.SizeOf<DevMode>(),
            dmPelsWidth = current.dmPelsWidth,
            dmPelsHeight = current.dmPelsHeight,
            dmDisplayFrequency = best.Value,
            dmBitsPerPel = current.dmBitsPerPel,
            dmFields = DmPelsWidth | DmPelsHeight | DmDisplayFrequency | DmBitsPerPel
        };

        var result = ChangeDisplaySettings(ref devMode, CdsUpdateRegistry);
        if (result != DispChangeSuccessful)
        {
            return Task.FromResult(ChangeOutcome.Failed(
                "Windows rechazó el cambio de frecuencia. El modo puede no estar soportado por el monitor o el cable.",
                $"código {result}"));
        }

        return Task.FromResult(ChangeOutcome.Ok($"Frecuencia establecida en {best.Value} Hz."));
    }

    public override Task<ChangeOutcome> RevertAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var state = JsonSerializer.Deserialize<State>(prior.StateJson);
        if (state is null) return Task.FromResult(ChangeOutcome.Failed("Respaldo ilegible."));

        var devMode = new DevMode
        {
            dmSize = (short)Marshal.SizeOf<DevMode>(),
            dmPelsWidth = state.Width,
            dmPelsHeight = state.Height,
            dmDisplayFrequency = state.Frequency,
            dmBitsPerPel = state.BitsPerPixel,
            dmFields = DmPelsWidth | DmPelsHeight | DmDisplayFrequency | DmBitsPerPel
        };

        var result = ChangeDisplaySettings(ref devMode, CdsUpdateRegistry);
        return Task.FromResult(result == DispChangeSuccessful
            ? ChangeOutcome.Ok("Modo de pantalla anterior restaurado.")
            : ChangeOutcome.Failed("No se pudo restaurar el modo de pantalla anterior.", $"código {result}"));
    }

    public override Task<bool?> IsAppliedAsync(CancellationToken ct)
    {
        var current = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
        if (!EnumDisplaySettings(null, EnumCurrentSettings, ref current)) return Task.FromResult<bool?>(null);
        var best = BestFrequency(current.dmPelsWidth, current.dmPelsHeight);
        if (best is null) return Task.FromResult<bool?>(null);
        return Task.FromResult<bool?>(current.dmDisplayFrequency >= best.Value);
    }

    public override Task<string> DescribeCurrentAsync(CancellationToken ct)
    {
        var mode = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
        if (!EnumDisplaySettings(null, EnumCurrentSettings, ref mode)) return Task.FromResult("(no disponible)");
        var best = BestFrequency(mode.dmPelsWidth, mode.dmPelsHeight);
        return Task.FromResult($"{mode.dmPelsWidth}x{mode.dmPelsHeight} @ {mode.dmDisplayFrequency} Hz (máx. {best?.ToString() ?? "?"} Hz)");
    }

    public static int? BestFrequency(int width, int height)
    {
        var mode = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
        var index = 0;
        int? best = null;

        while (EnumDisplaySettings(null, index, ref mode))
        {
            index++;
            if (mode.dmPelsWidth != width || mode.dmPelsHeight != height) continue;
            if (mode.dmDisplayFrequency <= 1) continue;
            if (best is null || mode.dmDisplayFrequency > best) best = mode.dmDisplayFrequency;
        }

        return best;
    }

    public static IReadOnlyList<int> AvailableFrequencies(int width, int height)
    {
        var mode = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
        var index = 0;
        var set = new SortedSet<int>(Comparer<int>.Create((a, b) => b.CompareTo(a)));

        while (EnumDisplaySettings(null, index, ref mode))
        {
            index++;
            if (mode.dmPelsWidth != width || mode.dmPelsHeight != height) continue;
            if (mode.dmDisplayFrequency <= 1) continue;
            set.Add(mode.dmDisplayFrequency);
        }

        return set.ToList();
    }

    private const int DmBitsPerPel = 0x00040000;
    private const int DmPelsWidth = 0x00080000;
    private const int DmPelsHeight = 0x00100000;
    private const int DmDisplayFrequency = 0x00400000;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DevMode devMode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int ChangeDisplaySettings(ref DevMode devMode, int flags);
}
