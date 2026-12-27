using System.Globalization;

namespace Heimdall.FalconBms
{
    /// <summary>Represents a DirectInput POV hat binding (<c>-3</c>) inside a Falcon BMS <c>.key</c> file.</summary>
    /// <param name="Callback">BMS simulator callback identifier (for example, <c>SimTrimNoseDown</c>).</param>
    /// <param name="PovHatIndex">Zero-based POV hat index.</param>
    /// <param name="Direction">Eight-way compass direction index (<c>0=N, 1=NE, 2=E, 3=SE, 4=S, 5=SW, 6=W, 7=NW</c>).</param>
    /// <param name="SoundId">BMS callback sound identifier.</param>
    /// <param name="ShiftFlagsToken">Raw flags token (typically <c>0x0</c>).</param>
    /// <param name="EndToken">Trailing token (typically <c>-1</c>).</param>
    /// <param name="LineIndex">Original 0-based line index in the parsed document, or -1 for newly added bindings.</param>
    public sealed record FalconBmsPovBinding(
        string Callback,
        int PovHatIndex,
        int Direction,
        int SoundId,
        string ShiftFlagsToken = "0x0",
        string EndToken = "-1",
        int LineIndex = -1)
    {
        #region BEGIN Public
        /// <summary>Gets the canonical HEIMDALL POV input key (for example, <c>JOY_BTN_POV1_U</c>).</summary>
        public string InputKey
        {
            get
            {
                var suffix = Direction switch
                {
                    0 => "U",
                    1 => "UR",
                    2 => "R",
                    3 => "DR",
                    4 => "D",
                    5 => "DL",
                    6 => "L",
                    7 => "UL",
                    _ => Direction.ToString(CultureInfo.InvariantCulture)
                };
                return string.Create(CultureInfo.InvariantCulture, $"JOY_BTN_POV{PovHatIndex + 1}_{suffix}");
            }
        }

        /// <summary>Formats this binding as a canonical Falcon BMS <c>.key</c> POV hat line.</summary>
        public string ToKeyLine() =>
            string.Create(
                CultureInfo.InvariantCulture,
                $"{Callback} {PovHatIndex} {SoundId} -3 {Direction} {ShiftFlagsToken} {EndToken}");
        #endregion END Public
    }
}
