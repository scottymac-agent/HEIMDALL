using System.Globalization;

namespace Heimdall.FalconBms
{
    /// <summary>Immutable parsed representation of a Falcon BMS <c>.key</c> file supporting lossless round-trip edits.</summary>
    public sealed class FalconBmsKeyDocument
    {
        /// <summary>Initializes a parsed Falcon BMS <c>.key</c> document.</summary>
        public FalconBmsKeyDocument(
            IReadOnlyList<string> lines,
            string lineEnding,
            bool hasTrailingNewline,
            FalconBmsUserConfig userConfig,
            IReadOnlyList<FalconBmsCatalogCommand> catalog,
            IReadOnlyList<FalconBmsDxButtonBinding> dxBindings,
            IReadOnlyList<FalconBmsPovBinding> povBindings)
        {
            Lines = lines ?? throw new ArgumentNullException(nameof(lines));
            LineEnding = lineEnding ?? throw new ArgumentNullException(nameof(lineEnding));
            HasTrailingNewline = hasTrailingNewline;
            UserConfig = userConfig ?? throw new ArgumentNullException(nameof(userConfig));
            Catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            DxBindings = dxBindings ?? throw new ArgumentNullException(nameof(dxBindings));
            PovBindings = povBindings ?? throw new ArgumentNullException(nameof(povBindings));
        }

        #region BEGIN Public
        /// <summary>Gets the raw document lines preserved for lossless serialization.</summary>
        public IReadOnlyList<string> Lines { get; }

        /// <summary>Gets the detected line ending (<c>\r\n</c> or <c>\n</c>).</summary>
        public string LineEnding { get; }

        /// <summary>Gets whether the original file ended with a trailing newline.</summary>
        public bool HasTrailingNewline { get; }

        /// <summary>Gets the button-stride and Pinky-shift configuration used to decode DX indices.</summary>
        public FalconBmsUserConfig UserConfig { get; }

        /// <summary>Gets the parsed simulator callback command catalog.</summary>
        public IReadOnlyList<FalconBmsCatalogCommand> Catalog { get; }

        /// <summary>Gets all DirectX button (<c>-2</c>) bindings in the document.</summary>
        public IReadOnlyList<FalconBmsDxButtonBinding> DxBindings { get; }

        /// <summary>Gets all DirectInput POV hat (<c>-3</c>) bindings in the document.</summary>
        public IReadOnlyList<FalconBmsPovBinding> PovBindings { get; }

        /// <summary>Computes the global DX button index for a device rank, 1-based button number, and optional Pinky shift.</summary>
        public int ComputeGlobalButtonIndex(int deviceIndex, int deviceButtonNumber, bool isShifted = false)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(deviceIndex);
            if (deviceButtonNumber < 1 || deviceButtonNumber > UserConfig.ButtonsPerDevice)
                throw new ArgumentOutOfRangeException(nameof(deviceButtonNumber));
            if (isShifted && UserConfig.PinkyShiftMagnitude <= 0)
                throw new InvalidOperationException("PinkyShiftMagnitude must be positive to compute a shifted DX button index.");

            var baseIndex = (deviceIndex * UserConfig.ButtonsPerDevice) + (deviceButtonNumber - 1);
            return isShifted ? UserConfig.PinkyShiftMagnitude + baseIndex : baseIndex;
        }

        /// <summary>Returns a new document with the specified DX button slot set or replaced losslessly.</summary>
        public FalconBmsKeyDocument WithDxBinding(
            string callback,
            int deviceIndex,
            int deviceButtonNumber,
            bool isShifted = false,
            bool isRelease = false,
            int? soundId = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(callback);
            var globalIndex = ComputeGlobalButtonIndex(deviceIndex, deviceButtonNumber, isShifted);
            var resolvedSoundId = soundId ?? ResolveSoundId(callback);
            var eventToken = isRelease ? "0x42" : "0";
            var updatedBinding = new FalconBmsDxButtonBinding(
                callback.Trim(),
                globalIndex,
                deviceIndex,
                deviceButtonNumber,
                isShifted,
                resolvedSoundId,
                isRelease,
                eventToken);

            var lines = Lines.ToList();
            var existing = DxBindings.FirstOrDefault(b => b.GlobalButtonIndex == globalIndex && b.IsRelease == isRelease);
            if (existing is not null && existing.LineIndex >= 0 && existing.LineIndex < lines.Count)
                lines[existing.LineIndex] = updatedBinding.ToKeyLine();
            else
                lines.Add(updatedBinding.ToKeyLine());

            return FalconBmsKeyParser.Parse(JoinLines(lines, LineEnding, HasTrailingNewline), UserConfig);
        }

        /// <summary>Returns a new document with any DX button binding matching the given slot removed.</summary>
        public FalconBmsKeyDocument WithoutDxBinding(int deviceIndex, int deviceButtonNumber, bool isShifted = false, bool isRelease = false)
        {
            var globalIndex = ComputeGlobalButtonIndex(deviceIndex, deviceButtonNumber, isShifted);
            var matching = DxBindings
                .Where(b => b.GlobalButtonIndex == globalIndex && b.IsRelease == isRelease && b.LineIndex >= 0)
                .Select(b => b.LineIndex)
                .OrderByDescending(i => i)
                .ToArray();
            if (matching.Length == 0)
                return this;

            var lines = Lines.ToList();
            foreach (var index in matching)
                lines.RemoveAt(index);

            return FalconBmsKeyParser.Parse(JoinLines(lines, LineEnding, HasTrailingNewline), UserConfig);
        }

        /// <summary>Returns a new document with the specified POV hat direction set or replaced losslessly.</summary>
        public FalconBmsKeyDocument WithPovBinding(string callback, int povHatIndex, int direction, int? soundId = null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(callback);
            ArgumentOutOfRangeException.ThrowIfNegative(povHatIndex);
            if (direction is < 0 or > 7) throw new ArgumentOutOfRangeException(nameof(direction));

            var resolvedSoundId = soundId ?? ResolveSoundId(callback);
            var updatedBinding = new FalconBmsPovBinding(callback.Trim(), povHatIndex, direction, resolvedSoundId);
            var lines = Lines.ToList();
            var existing = PovBindings.FirstOrDefault(b => b.PovHatIndex == povHatIndex && b.Direction == direction);
            if (existing is not null && existing.LineIndex >= 0 && existing.LineIndex < lines.Count)
                lines[existing.LineIndex] = updatedBinding.ToKeyLine();
            else
                lines.Add(updatedBinding.ToKeyLine());

            return FalconBmsKeyParser.Parse(JoinLines(lines, LineEnding, HasTrailingNewline), UserConfig);
        }

        /// <summary>Returns a new document with any POV hat binding matching the given hat and direction removed.</summary>
        public FalconBmsKeyDocument WithoutPovBinding(int povHatIndex, int direction)
        {
            var matching = PovBindings
                .Where(b => b.PovHatIndex == povHatIndex && b.Direction == direction && b.LineIndex >= 0)
                .Select(b => b.LineIndex)
                .OrderByDescending(i => i)
                .ToArray();
            if (matching.Length == 0)
                return this;

            var lines = Lines.ToList();
            foreach (var index in matching)
                lines.RemoveAt(index);

            return FalconBmsKeyParser.Parse(JoinLines(lines, LineEnding, HasTrailingNewline), UserConfig);
        }

        /// <summary>Re-indexes all DX button bindings when devices are added or removed, updating Pinky-shift offsets losslessly.</summary>
        public FalconBmsKeyDocument ReindexDevices(Func<int, int?> mapDeviceIndex, int newPinkyShiftMagnitude)
        {
            ArgumentNullException.ThrowIfNull(mapDeviceIndex);
            var updatedConfig = UserConfig with { PinkyShiftMagnitude = newPinkyShiftMagnitude };
            var lines = Lines.ToList();
            var toRemove = new List<int>();

            foreach (var dx in DxBindings)
            {
                if (dx.LineIndex < 0 || dx.LineIndex >= lines.Count)
                    continue;
                var mappedDevice = mapDeviceIndex(dx.DeviceIndex);
                if (mappedDevice is null)
                {
                    toRemove.Add(dx.LineIndex);
                    continue;
                }
                var newGlobal = (mappedDevice.Value * updatedConfig.ButtonsPerDevice) + (dx.DeviceButtonNumber - 1)
                    + (dx.IsShifted ? newPinkyShiftMagnitude : 0);
                if (newGlobal != dx.GlobalButtonIndex)
                {
                    var updated = dx with { DeviceIndex = mappedDevice.Value, GlobalButtonIndex = newGlobal };
                    lines[dx.LineIndex] = updated.ToKeyLine();
                }
            }

            foreach (var index in toRemove.OrderByDescending(i => i))
                lines.RemoveAt(index);

            return FalconBmsKeyParser.Parse(JoinLines(lines, LineEnding, HasTrailingNewline), updatedConfig);
        }

        /// <summary>Serializes the document back to Falcon BMS <c>.key</c> text, preserving untouched lines and line endings.</summary>
        public string Serialize() => JoinLines(Lines, LineEnding, HasTrailingNewline);
        #endregion END Public

        #region BEGIN private helpers
        private int ResolveSoundId(string callback)
        {
            var match = Catalog.FirstOrDefault(c => string.Equals(c.Callback, callback, StringComparison.OrdinalIgnoreCase));
            return match?.SoundId ?? -1;
        }

        private static string JoinLines(IReadOnlyList<string> lines, string lineEnding, bool hasTrailingNewline)
        {
            if (lines.Count == 0)
                return string.Empty;
            var joined = string.Join(lineEnding, lines);
            return hasTrailingNewline ? joined + lineEnding : joined;
        }
        #endregion END private helpers
    }
}
