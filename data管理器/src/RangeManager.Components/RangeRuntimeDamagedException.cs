namespace RangeManager.App;

/// <summary>
/// Raised when the persisted range runtime needs repair before the editor may
/// open or overwrite the executable. Carries the probe so the UI can show the
/// exact hook/pointer evidence.
/// </summary>
public sealed class RangeRuntimeDamagedException : Exception
{
    public RangeRuntimeDamagedException(RangeRuntimeProbe probe)
        : base(probe.Summary)
    {
        Probe = probe;
    }

    public RangeRuntimeProbe Probe { get; }
}
