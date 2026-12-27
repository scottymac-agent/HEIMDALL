using System.Globalization;

namespace Heimdall.FalconBms
{
    /// <summary>Parses Falcon BMS <c>.key</c> files into command catalogs, DirectX button bindings, and POV hat bindings.</summary>
    public static class FalconBmsKeyParser
    {
        #region BEGIN Public
        /// <summary>Parses a Falcon BMS <c>.key</c> document while preserving raw lines for lossless serialization.</summary>
        /// <param name="text">Raw text of <c>BMS - Auto.key</c>, <c>BMS - Full.key</c>, or aircraft variant.</param>
        /// <param name="userConfig">Optional launcher stride/shift settings; defaults to 128 buttons/device.</param>
        public static FalconBmsKeyDocument Parse(string text, FalconBmsUserConfig? userConfig = null)
        {
            ArgumentNullException.ThrowIfNull(text);
            var config = userConfig ?? FalconBmsUserConfig.Default;
            var lineEnding = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
            var hasTrailingNewline = text.EndsWith('\n');
            var rawLines = SplitLines(text);

            var catalog = new List<FalconBmsCatalogCommand>();
            var dxBindings = new List<FalconBmsDxButtonBinding>();
            var povBindings = new List<FalconBmsPovBinding>();
            var currentSection = string.Empty;

            for (var i = 0; i < rawLines.Count; i++)
            {
                var trimmed = rawLines[i].Trim();
                if (trimmed.Length == 0 || trimmed.StartsWith('#'))
                    continue;

                if (TryParseQuotedCatalogLine(trimmed, ref currentSection, out var command))
                {
                    if (command is not null)
                        catalog.Add(command);
                    continue;
                }

                if (TryParseDxOrPovLine(trimmed, i, config, out var dxBinding, out var povBinding))
                {
                    if (dxBinding is not null)
                        dxBindings.Add(dxBinding);
                    else if (povBinding is not null)
                        povBindings.Add(povBinding);
                }
            }

            return new FalconBmsKeyDocument(rawLines, lineEnding, hasTrailingNewline, config, catalog, dxBindings, povBindings);
        }
        #endregion END Public

        #region BEGIN private helpers
        private static List<string> SplitLines(string text)
        {
            if (text.Length == 0)
                return [];

            var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
            var parts = normalized.Split('\n').ToList();
            if (text.EndsWith('\n') && parts.Count > 0 && parts[^1].Length == 0)
                parts.RemoveAt(parts.Count - 1);
            return parts;
        }

        private static bool TryParseQuotedCatalogLine(string line, ref string currentSection, out FalconBmsCatalogCommand? command)
        {
            command = null;
            var quoteStart = line.IndexOf('"');
            if (quoteStart < 0)
                return false;

            var quoteEnd = line.LastIndexOf('"');
            var description = quoteEnd > quoteStart
                ? line[(quoteStart + 1)..quoteEnd].Trim()
                : line[(quoteStart + 1)..].Trim();

            var prefix = line[..quoteStart].Trim();
            var parts = prefix.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 8)
                return true;

            var callback = parts[0];
            if (string.Equals(callback, "SimDoNothing", StringComparison.OrdinalIgnoreCase))
            {
                if (parts[7] == "-1" && description.Length > 0)
                    currentSection = description.Trim('=', ' ');
                return true;
            }

            var soundId = int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedSound) ? parsedSound : -1;
            var modBits = int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsedMod) ? parsedMod : 0;
            command = new FalconBmsCatalogCommand(callback, soundId, description, currentSection, parts[3], modBits);
            return true;
        }

        private static bool TryParseDxOrPovLine(
            string line,
            int lineIndex,
            FalconBmsUserConfig config,
            out FalconBmsDxButtonBinding? dxBinding,
            out FalconBmsPovBinding? povBinding)
        {
            dxBinding = null;
            povBinding = null;

            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 7)
                return false;

            var callback = parts[0];
            if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var primaryIndex) ||
                !int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var soundId))
                return false;

            if (parts[3] == "-2")
            {
                var isShifted = config.PinkyShiftMagnitude > 0 && primaryIndex >= config.PinkyShiftMagnitude;
                var unshiftedIndex = isShifted ? primaryIndex - config.PinkyShiftMagnitude : primaryIndex;
                var stride = Math.Max(1, config.ButtonsPerDevice);
                var deviceIndex = unshiftedIndex / stride;
                var buttonNumber = (unshiftedIndex % stride) + 1;
                var isRelease = string.Equals(parts[4], "0x42", StringComparison.OrdinalIgnoreCase);
                dxBinding = new FalconBmsDxButtonBinding(
                    callback, primaryIndex, deviceIndex, buttonNumber, isShifted, soundId, isRelease, parts[4], parts[5], parts[6], lineIndex);
                return true;
            }

            if (parts[3] == "-3" && int.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out var direction))
            {
                povBinding = new FalconBmsPovBinding(callback, primaryIndex, direction, soundId, parts[5], parts[6], lineIndex);
                return true;
            }

            return false;
        }
        #endregion END private helpers
    }
}
