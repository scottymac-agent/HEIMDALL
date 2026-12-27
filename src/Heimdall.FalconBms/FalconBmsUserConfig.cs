using System.Globalization;

namespace Heimdall.FalconBms
{
    /// <summary>Captures controller-relevant launcher settings from <c>Falcon BMS User.cfg</c>.</summary>
    /// <param name="ButtonsPerDevice">Number of DirectX button slots allocated per controller (BMS 4.38 default: 128).</param>
    /// <param name="PinkyShiftMagnitude">Global DX button index offset added to Pinky-shifted bindings (typically <c>deviceCount * ButtonsPerDevice</c>).</param>
    public sealed record FalconBmsUserConfig(int ButtonsPerDevice = 128, int PinkyShiftMagnitude = 0)
    {
        #region BEGIN Public
        /// <summary>Gets the default BMS 4.38 configuration (128 buttons per device, no explicit shift offset).</summary>
        public static FalconBmsUserConfig Default { get; } = new(128, 0);

        /// <summary>Parses <c>g_nButtonsPerDevice</c> and <c>g_nHotasPinkyShiftMagnitude</c> from <c>Falcon BMS User.cfg</c>.</summary>
        /// <param name="text">Contents of <c>Falcon BMS User.cfg</c>.</param>
        /// <param name="deviceCount">Optional device count from <c>DeviceSorting.txt</c> used as fallback when shift magnitude is absent.</param>
        public static FalconBmsUserConfig Parse(string text, int deviceCount = 0)
        {
            ArgumentNullException.ThrowIfNull(text);
            var buttonsPerDevice = 128;
            var shiftMagnitude = 0;

            foreach (var rawLine in text.Split('\n'))
            {
                var line = StripLineComment(rawLine).Trim();
                if (line.Length == 0 || !line.StartsWith("set ", StringComparison.OrdinalIgnoreCase))
                    continue;

                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 3 || !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var value))
                    continue;

                if (string.Equals(parts[1], "g_nButtonsPerDevice", StringComparison.OrdinalIgnoreCase) && value > 0)
                    buttonsPerDevice = value;
                else if (string.Equals(parts[1], "g_nHotasPinkyShiftMagnitude", StringComparison.OrdinalIgnoreCase) && value >= 0)
                    shiftMagnitude = value;
            }

            if (shiftMagnitude == 0 && deviceCount > 0)
                shiftMagnitude = deviceCount * buttonsPerDevice;

            return new FalconBmsUserConfig(buttonsPerDevice, shiftMagnitude);
        }

        /// <summary>Updates or appends <c>g_nHotasPinkyShiftMagnitude</c> (and <c>g_nButtonsPerDevice</c> if absent) in <c>Falcon BMS User.cfg</c>.</summary>
        public static string WithPinkyShiftMagnitude(string? existingText, int buttonsPerDevice, int pinkyShiftMagnitude)
        {
            var lines = string.IsNullOrEmpty(existingText)
                ? new List<string>()
                : existingText.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n').ToList();
            if (lines.Count > 0 && lines[^1].Length == 0)
                lines.RemoveAt(lines.Count - 1);

            var hasButtons = false;
            var hasShift = false;
            for (var i = 0; i < lines.Count; i++)
            {
                var trimmed = StripLineComment(lines[i]).Trim();
                if (!trimmed.StartsWith("set ", StringComparison.OrdinalIgnoreCase))
                    continue;
                var parts = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 3) continue;
                if (string.Equals(parts[1], "g_nButtonsPerDevice", StringComparison.OrdinalIgnoreCase))
                    hasButtons = true;
                else if (string.Equals(parts[1], "g_nHotasPinkyShiftMagnitude", StringComparison.OrdinalIgnoreCase))
                {
                    lines[i] = string.Create(CultureInfo.InvariantCulture, $"set g_nHotasPinkyShiftMagnitude {pinkyShiftMagnitude} // LAUNCHER OVERRIDE");
                    hasShift = true;
                }
            }

            if (!hasButtons)
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"set g_nButtonsPerDevice {buttonsPerDevice} // LAUNCHER OVERRIDE"));
            if (!hasShift)
                lines.Add(string.Create(CultureInfo.InvariantCulture, $"set g_nHotasPinkyShiftMagnitude {pinkyShiftMagnitude} // LAUNCHER OVERRIDE"));

            return string.Join("\r\n", lines) + "\r\n";
        }
        #endregion END Public

        #region BEGIN private helpers
        private static string StripLineComment(string line)
        {
            var index = line.IndexOf("//", StringComparison.Ordinal);
            return index >= 0 ? line[..index] : line;
        }
        #endregion END private helpers
    }
}
