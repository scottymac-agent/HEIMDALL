namespace Heimdall.FalconBms
{
    /// <summary>Native Falcon BMS evidence preserved in the portable profile envelope for lossless round-trip export.</summary>
    /// <param name="ContextId">Workspace context identifier (for example, <c>f16</c> or <c>f15c</c>).</param>
    /// <param name="KeyFileName">Original <c>.key</c> filename (for example, <c>BMS - Auto.key</c>).</param>
    /// <param name="KeyText">Full verbatim <c>.key</c> file text.</param>
    /// <param name="DeviceSortingText">Optional verbatim <c>DeviceSorting.txt</c> text.</param>
    /// <param name="UserConfigText">Optional verbatim <c>Falcon BMS User.cfg</c> text.</param>
    /// <param name="AxisMappingBase64">Optional base64-encoded 504-byte <c>axismapping.dat</c> binary buffer.</param>
    /// <param name="PovDeviceIndex">Optional zero-based device index owning POV hat bindings in HEIMDALL's projection.</param>
    public sealed record FalconBmsNativeEvidence(
        string ContextId,
        string KeyFileName,
        string KeyText,
        string? DeviceSortingText = null,
        string? UserConfigText = null,
        string? AxisMappingBase64 = null,
        int? PovDeviceIndex = null);
}
