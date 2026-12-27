namespace Heimdall.FalconBms
{
    /// <summary>Represents one bound physical controller axis entry decoded from Falcon BMS <c>axismapping.dat</c>.</summary>
    /// <param name="SlotIndex">Zero-based slot index (0..29) in <c>axismapping.dat</c>.</param>
    /// <param name="AxisId">Canonical Falcon BMS axis identifier (for example, <c>AXIS_PITCH</c>).</param>
    /// <param name="DisplayName">Human-readable axis label (for example, <c>Pitch</c>).</param>
    /// <param name="DeviceIndex">Zero-based controller rank in <c>DeviceSorting.txt</c>.</param>
    /// <param name="DirectInputAxis">DirectInput axis channel index (0=X, 1=Y, 2=Z, 3=RX, 4=RY, 5=RZ, 6=SLIDER0, 7=SLIDER1).</param>
    /// <param name="CanonicalAxis">Canonical HEIMDALL axis key (for example, <c>JOY_X</c>, <c>JOY_Y</c>, <c>JOY_RZ</c>).</param>
    /// <param name="Deadzone">Raw BMS deadzone integer stored in <c>axismapping.dat</c>.</param>
    /// <param name="Saturation">Raw BMS saturation integer stored in <c>axismapping.dat</c>.</param>
    public sealed record FalconBmsAxisBinding(
        int SlotIndex,
        string AxisId,
        string DisplayName,
        int DeviceIndex,
        int DirectInputAxis,
        string CanonicalAxis,
        int Deadzone,
        int Saturation);
}
