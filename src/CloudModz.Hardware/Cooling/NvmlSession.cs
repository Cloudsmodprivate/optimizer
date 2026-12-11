using System.Runtime.InteropServices;
using System.Text;
using CloudModz.Core.Models;
using Microsoft.Extensions.Logging;

namespace CloudModz.Hardware.Cooling;

/// <summary>
/// Enlace directo con NVML (nvidia-smi). Solo se usa para leer temperatura y, si el
/// controlador lo permite, fijar el porcentaje de los ventiladores de la GPU.
/// No se escriben registros ni se habla con el EC: si NVML no lo expone, no se toca.
/// </summary>
internal sealed class NvmlSession : IDisposable
{
    private const int Success = 0;
    private const uint GpuTemperatureSensor = 0;
    private const string Library = "nvml.dll";

    private readonly ILogger _logger;
    private readonly List<Device> _devices = [];
    private bool _initialized;

    private sealed record Device(string Name, IntPtr Handle, uint FanCount);

    public NvmlSession(ILogger logger)
    {
        _logger = logger;
        _initialized = TryInitialize();
    }

    public bool IsAvailable => _initialized;

    public IReadOnlyList<DeviceInfo> Devices => _devices
        .Select(d => new DeviceInfo(d.Name, d.FanCount))
        .ToArray();

    public readonly record struct DeviceInfo(string Name, uint FanCount);

    private bool TryInitialize()
    {
        try
        {
            if (!NativeLibrary.TryLoad(Library, out var probe))
            {
                _logger.LogInformation("NVML no está instalado; el control de ventiladores de GPU no está disponible.");
                return false;
            }

            NativeLibrary.Free(probe);

            if (nvmlInit_v2() != Success)
            {
                _logger.LogWarning("NVML se cargó pero no pudo inicializarse.");
                return false;
            }

            if (nvmlDeviceGetCount_v2(out var count) != Success || count == 0) return false;

            for (uint index = 0; index < count; index++)
            {
                if (nvmlDeviceGetHandleByIndex_v2(index, out var handle) != Success) continue;

                var name = new StringBuilder(96);
                var nameResult = nvmlDeviceGetName(handle, name, (uint)name.Capacity);
                var fanCount = 0u;
                var fanResult = nvmlDeviceGetNumFans(handle, out fanCount);

                _devices.Add(new Device(
                    nameResult == Success ? name.ToString() : $"GPU {index}",
                    handle,
                    fanResult == Success ? fanCount : 0));
            }

            return _devices.Count > 0;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
        catch (EntryPointNotFoundException ex)
        {
            _logger.LogWarning(ex, "La versión de NVML instalada no expone las funciones esperadas.");
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "No se pudo inicializar NVML.");
            return false;
        }
    }

    public bool TryReadTemperature(int deviceIndex, out double celsius)
    {
        celsius = 0;
        if (!_initialized || deviceIndex < 0 || deviceIndex >= _devices.Count) return false;

        try
        {
            if (nvmlDeviceGetTemperature(_devices[deviceIndex].Handle, GpuTemperatureSensor, out var value) != Success)
            {
                return false;
            }

            celsius = value;
            return celsius is > 0 and < 150;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    public bool TryReadFanSpeed(int deviceIndex, uint fanIndex, out uint percent)
    {
        percent = 0;
        if (!_initialized || deviceIndex < 0 || deviceIndex >= _devices.Count) return false;

        try
        {
            return nvmlDeviceGetFanSpeed_v2(_devices[deviceIndex].Handle, fanIndex, out percent) == Success;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    public bool TryReadFanRpm(int deviceIndex, uint fanIndex, out uint rpm)
    {
        rpm = 0;
        if (!_initialized || deviceIndex < 0 || deviceIndex >= _devices.Count) return false;

        try
        {
            return nvmlDeviceGetFanSpeedRPM(_devices[deviceIndex].Handle, fanIndex, out rpm) == Success;
        }
        catch (EntryPointNotFoundException)
        {
            // NVML antiguo: el porcentaje sigue siendo válido, las RPM no están disponibles.
            return false;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    public bool TrySetFanPercent(int deviceIndex, uint fanIndex, int percent)
    {
        if (!_initialized || deviceIndex < 0 || deviceIndex >= _devices.Count) return false;

        try
        {
            var value = (uint)Math.Clamp(percent, FanCurve.MinPercent, FanCurve.MaxPercent);
            return nvmlDeviceSetFanSpeed_v2(_devices[deviceIndex].Handle, fanIndex, value) == Success;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    public bool TryRestoreAutomatic(int deviceIndex, uint fanIndex)
    {
        if (!_initialized || deviceIndex < 0 || deviceIndex >= _devices.Count) return false;

        try
        {
            return nvmlDeviceSetDefaultFanSpeed_v2(_devices[deviceIndex].Handle, fanIndex) == Success;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (!_initialized) return;

        try
        {
            nvmlShutdown();
        }
        catch
        {
            // El controlador puede haberse descargado; no hay nada que restaurar aquí.
        }
        finally
        {
            _initialized = false;
        }
    }

    [DllImport(Library)] private static extern int nvmlInit_v2();
    [DllImport(Library)] private static extern int nvmlShutdown();
    [DllImport(Library)] private static extern int nvmlDeviceGetCount_v2(out uint count);
    [DllImport(Library)] private static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
    [DllImport(Library, CharSet = CharSet.Ansi)] private static extern int nvmlDeviceGetName(IntPtr device, StringBuilder name, uint length);
    [DllImport(Library)] private static extern int nvmlDeviceGetTemperature(IntPtr device, uint sensorType, out uint temperature);
    [DllImport(Library)] private static extern int nvmlDeviceGetNumFans(IntPtr device, out uint fanCount);
    [DllImport(Library)] private static extern int nvmlDeviceGetFanSpeed_v2(IntPtr device, uint fan, out uint speed);
    [DllImport(Library)] private static extern int nvmlDeviceGetFanSpeedRPM(IntPtr device, uint fan, out uint speed);
    [DllImport(Library)] private static extern int nvmlDeviceSetFanSpeed_v2(IntPtr device, uint fan, uint speed);
    [DllImport(Library)] private static extern int nvmlDeviceSetDefaultFanSpeed_v2(IntPtr device, uint fan);
}
