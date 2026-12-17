using System.Runtime.InteropServices;

namespace GufoManager.Core.Util;

/// <summary>One reading of the GPU: temperatures in °C, power in watts, clock in MHz, use in %. Null when not reported.</summary>
public sealed record GpuReading(DateTime Time, double? Temperature, double? Hotspot, double? Power, double? BoardPower, int? ClockMhz, double? Usage)
{
    /// <summary>The power figure to show: the whole package when reported, else the GPU's own.</summary>
    public double? Watts => BoardPower is > 0 ? BoardPower : Power;

    /// <summary>The temperature to judge heat by: the hottest spot when reported.</summary>
    public double? Hottest => Hotspot is > 0 ? Hotspot : Temperature;
}

/// <summary>
/// 0.43.0: reads the AMD GPU's temperature, power, clock and use through AMD's ADLX library (amdadlx64.dll, which the
/// AMD driver installs), read-only. ADLX's interfaces are C++ vtables; the slot numbers below follow the C vtables in
/// the ADLX SDK headers (ISystem.h, IPerformanceMonitoring.h), which only ever add slots at the end within ADLX 1.x.
/// Any failure it can see makes it unavailable. A wrong slot would crash the process (.NET doesn't deliver access
/// violations to catch blocks), so the guard is the version check: only ADLX 1.x is called at all.
/// </summary>
public sealed class GpuSensors : IDisposable
{
    private const int OK = 0;
    /// <summary>The ADLX major version the slots below come from (ADLX keeps 1.x vtables append-only).</summary>
    public const ulong KnownMajor = 1;
    // IADLXSystem: GetHybridGraphicsType, GetGPUs, QueryInterface, GetDisplaysServices, GetDesktopsServices,
    // GetGPUsChangedHandling, EnableLog, Get3DSettingsServices, GetGPUTuningServices, GetPerformanceMonitoringServices
    private const int SysGetGpus = 1, SysGetPerfServices = 9;
    // IADLXGPUList (IADLXList): Acquire, Release, QueryInterface, Size, Empty, Begin, End, At, Clear, Remove_Back, Add_Back, At_GPUList
    private const int ListRelease = 1, ListSize = 3, ListAtGpu = 11;
    // IADLXPerformanceMonitoringServices: ... GetCurrentGPUMetrics is slot 18
    private const int PmsGetCurrentGpuMetrics = 18;
    // IADLXGPUMetrics: Acquire, Release, QueryInterface, TimeStamp, GPUUsage, GPUClockSpeed, GPUVRAMClockSpeed,
    // GPUTemperature, GPUHotspotTemperature, GPUPower, GPUTotalBoardPower
    private const int MetRelease = 1, MetUsage = 4, MetClock = 5, MetTemp = 7, MetHotspot = 8, MetPower = 9, MetBoardPower = 10;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int QueryFullVersionFn(out ulong version);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int InitializeFn(ulong version, out IntPtr system);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int TerminateFn();
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetPtrFn(IntPtr self, out IntPtr result);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate uint SizeFn(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate long ReleaseFn(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int AtFn(IntPtr self, uint index, out IntPtr item);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int MetricsFn(IntPtr self, IntPtr gpu, out IntPtr metrics);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int DoubleFn(IntPtr self, out double value);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int IntFn(IntPtr self, out int value);

    private readonly object _lock = new();
    private IntPtr _lib, _pms, _gpu;
    private TerminateFn? _terminate;

    /// <summary>Why there are no readings ("no AMD driver", ...), or null when there are.</summary>
    public string? Problem { get; private set; }

    public bool Available => _gpu != IntPtr.Zero;

    private GpuSensors() { }

    /// <summary>Opens ADLX; check <see cref="Available"/>.</summary>
    public static GpuSensors Open()
    {
        var s = new GpuSensors();
        try { s.Init(); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or SEHException or InvalidOperationException)
        {
            s.Problem = "AMD's monitoring library didn't answer (" + e.GetType().Name + ").";
            s._gpu = IntPtr.Zero;
        }
        return s;
    }

    private void Init()
    {
        if (!NativeLibrary.TryLoad("amdadlx64.dll", out _lib)) { Problem = "The AMD graphics driver on this PC doesn't give readings (its ADLX library, amdadlx64.dll, isn't there)."; return; }
        var query = Fn<QueryFullVersionFn>(NativeLibrary.GetExport(_lib, "ADLXQueryFullVersion"));
        var init = Fn<InitializeFn>(NativeLibrary.GetExport(_lib, "ADLXInitialize"));
        _terminate = Fn<TerminateFn>(NativeLibrary.GetExport(_lib, "ADLXTerminate"));
        if (query(out var version) != OK) { Problem = "AMD's monitoring library didn't give its version."; return; }
        if (!KnownVersion(version)) { Problem = $"AMD's monitoring library is version {VersionText(version)}, which Gufo Manager doesn't know yet, so it isn't read."; return; }
        if (init(version, out var system) != OK || system == IntPtr.Zero) { Problem = "AMD's monitoring library didn't start."; return; }
        if (Slot<GetPtrFn>(system, SysGetPerfServices)(system, out _pms) != OK || _pms == IntPtr.Zero) { Problem = "The AMD driver has no performance monitoring."; return; }
        if (Slot<GetPtrFn>(system, SysGetGpus)(system, out var list) != OK || list == IntPtr.Zero) { Problem = "The AMD driver listed no GPU."; return; }
        try
        {
            if (Slot<SizeFn>(list, ListSize)(list) == 0) { Problem = "The AMD driver listed no GPU."; return; }
            if (Slot<AtFn>(list, ListAtGpu)(list, 0, out _gpu) != OK) { _gpu = IntPtr.Zero; Problem = "The AMD driver listed no GPU."; }
        }
        finally { Slot<ReleaseFn>(list, ListRelease)(list); }
    }

    /// <summary>The GPU now, or null when it can't be read.</summary>
    public GpuReading? Read()
    {
        lock (_lock)
        {
            if (_gpu == IntPtr.Zero) return null;
            try
            {
                if (Slot<MetricsFn>(_pms, PmsGetCurrentGpuMetrics)(_pms, _gpu, out var m) != OK || m == IntPtr.Zero) return null;
                try
                {
                    double? D(int slot) => Slot<DoubleFn>(m, slot)(m, out var v) == OK && v > 0 && v < 10000 ? Math.Round(v, 1) : null;
                    int? I(int slot) => Slot<IntFn>(m, slot)(m, out var v) == OK && v > 0 ? v : null;
                    // Use may be 0 (an idle GPU); the others are 0 only when not reported.
                    double? U() => Slot<DoubleFn>(m, MetUsage)(m, out var v) == OK && v >= 0 && v <= 100 ? Math.Round(v, 1) : null;
                    return new GpuReading(DateTime.Now, D(MetTemp), D(MetHotspot), D(MetPower), D(MetBoardPower), I(MetClock), U());
                }
                finally { Slot<ReleaseFn>(m, MetRelease)(m); }
            }
            catch (SEHException) { _gpu = IntPtr.Zero; Problem = "AMD's monitoring library stopped answering."; return null; }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_lib == IntPtr.Zero) return;
            try
            {
                if (_gpu != IntPtr.Zero) Slot<ReleaseFn>(_gpu, ListRelease)(_gpu);   // IADLXInterface: Release is slot 1
                if (_pms != IntPtr.Zero) Slot<ReleaseFn>(_pms, ListRelease)(_pms);
            }
            catch (SEHException) { }
            _gpu = IntPtr.Zero; _pms = IntPtr.Zero;
            try { _terminate?.Invoke(); } catch (SEHException) { }
            NativeLibrary.Free(_lib); _lib = IntPtr.Zero;
        }
    }

    /// <summary>ADLX packs its version as major &lt;&lt; 48 | minor &lt;&lt; 32 | release &lt;&lt; 16 | build.</summary>
    public static bool KnownVersion(ulong version) => version >> 48 == KnownMajor;

    public static string VersionText(ulong version) =>
        $"{version >> 48}.{(version >> 32) & 0xFFFF}.{(version >> 16) & 0xFFFF}.{version & 0xFFFF}";

    private static T Fn<T>(IntPtr p) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(p);
    private static T Slot<T>(IntPtr obj, int slot) where T : Delegate =>
        Fn<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size));
}
