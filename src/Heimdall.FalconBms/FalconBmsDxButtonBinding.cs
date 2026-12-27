using System.Globalization;

namespace Heimdall.FalconBms
{
    /// <summary>Represents a DirectX button binding (<c>-2</c>) inside a Falcon BMS <c>.key</c> file.</summary>
    /// <param name="Callback">BMS simulator callback identifier (for example, <c>SimCBEOSB_1L</c>).</param>
    /// <param name="GlobalButtonIndex">Flattened global DirectX button index stored in the <c>.key</c> file.</param>
    /// <param name="DeviceIndex">Zero-based controller rank in <c>DeviceSorting.txt</c>.</param>
    /// <param name="DeviceButtonNumber">One-based physical button number on the controller (<c>1..ButtonsPerDevice</c>).</param>
    /// <param name="IsShifted">True when this binding lives in the Pinky-shifted DX layer.</param>
    /// <param name="SoundId">BMS callback sound identifier (for example, <c>8</c> or <c>-1</c>).</param>
    /// <param name="IsRelease">True when triggered on button release (<c>0x42</c>); false for press (<c>0</c>).</param>
    /// <param name="EventFlagToken">Raw event flag token (for example, <c>0</c> or <c>0x42</c>).</param>
    /// <param name="ShiftFlagsToken">Raw flags token (typically <c>0x0</c>).</param>
    /// <param name="EndToken">Trailing token (typically <c>-1</c>).</param>
    /// <param name="LineIndex">Original 0-based line index in the parsed document, or -1 for newly added bindings.</param>
    public sealed record FalconBmsDxButtonBinding(
        string Callback,
        int GlobalButtonIndex,
        int DeviceIndex,
        int DeviceButtonNumber,
        bool IsShifted,
        int SoundId,
        bool IsRelease = false,
        string EventFlagToken = "0",
        string ShiftFlagsToken = "0x0",
        string EndToken = "-1",
        int LineIndex = -1)
    {
        #region BEGIN Public
        /// <summary>Gets the canonical HEIMDALL input key for this button (for example, <c>JOY_BTN1</c> or <c>JOY_BTN1+SHIFT</c>).</summary>
        public string InputKey => IsShifted
            ? string.Create(CultureInfo.InvariantCulture, $"JOY_BTN{DeviceButtonNumber}+SHIFT")
            : string.Create(CultureInfo.InvariantCulture, $"JOY_BTN{DeviceButtonNumber}");

        /// <summary>Formats this binding as a canonical Falcon BMS <c>.key</c> DirectX button line.</summary>
        public string ToKeyLine() =>
            string.Create(
                CultureInfo.InvariantCulture,
                $"{Callback} {GlobalButtonIndex} {SoundId} -2 {EventFlagToken} {ShiftFlagsToken} {EndToken}");
        #endregion END Public
    }
}
