using System.Buffers.Binary;

namespace Heimdall.FalconBms
{
    /// <summary>Parses and edits Falcon BMS 4.35–4.38 binary <c>axismapping.dat</c> files (24-byte header + 30 × 16-byte axis slots).</summary>
    public static class FalconBmsAxisMapping
    {
        private const int HeaderBytes = 24;
        private const int RecordBytes = 16;
        private const int DeviceOffset = 2;

        private static readonly string[] CanonicalAxisKeys =
            ["JOY_X", "JOY_Y", "JOY_Z", "JOY_RX", "JOY_RY", "JOY_RZ", "JOY_SLIDER1", "JOY_SLIDER2"];

        private static readonly Dictionary<string, int> CanonicalAxisToIndex = new(StringComparer.OrdinalIgnoreCase)
        {
            ["JOY_X"] = 0,
            ["JOY_Y"] = 1,
            ["JOY_Z"] = 2,
            ["JOY_RX"] = 3,
            ["JOY_RY"] = 4,
            ["JOY_RZ"] = 5,
            ["JOY_SLIDER1"] = 6,
            ["JOY_SLIDER2"] = 7
        };

        private static readonly KeyValuePair<string, string>[] SlotDefinitions =
        [
            new("AXIS_PITCH", "Pitch"),
            new("AXIS_ROLL", "Roll"),
            new("AXIS_YAW", "Yaw"),
            new("AXIS_THROTTLE", "Throttle"),
            new("AXIS_THROTTLE2", "Throttle Right"),
            new("AXIS_BRAKE_LEFT", "Toe Brake Left"),
            new("AXIS_BRAKE_RIGHT", "Toe Brake Right"),
            new("AXIS_FOV", "Field of View (FOV)"),
            new("AXIS_TRIM_PITCH", "Trim: Pitch"),
            new("AXIS_TRIM_YAW", "Trim: Yaw"),
            new("AXIS_TRIM_ROLL", "Trim: Roll"),
            new("AXIS_ANT_ELEV", "Radar Antenna Elevation"),
            new("AXIS_RANGE_KNOB", "Radar Range Knob"),
            new("AXIS_CURSOR_X", "Radar Cursor X"),
            new("AXIS_CURSOR_Y", "Radar Cursor Y"),
            new("AXIS_COMM_VOLUME_1", "COMM Channel 1 Volume"),
            new("AXIS_COMM_VOLUME_2", "COMM Channel 2 Volume"),
            new("AXIS_MSL_VOLUME", "Missile Volume"),
            new("AXIS_THREAT_VOLUME", "Threat Volume"),
            new("AXIS_INTERCOM_VOLUME", "Intercom Volume"),
            new("AXIS_AIVSIVC_VOLUME", "AI vs IVC Balance"),
            new("AXIS_HUD_BRIGHTNESS", "HUD Brightness"),
            new("AXIS_HUD_FLIR_BRIGHTNESS", "FLIR Brightness"),
            new("AXIS_HMS_BRT", "HMS Brightness"),
            new("AXIS_RET_DEPR", "Reticle Depression"),
            new("AXIS_ZOOM", "Camera Distance / Zoom"),
            new("AXIS_HSI_COURSE", "HSI Course Knob"),
            new("AXIS_HSI_HEADING", "HSI Heading Knob"),
            new("AXIS_ALTIMETER", "Altimeter Knob"),
            new("AXIS_ILS_VOLUME", "ILS Volume Knob")
        ];

        private static readonly Dictionary<string, int> AxisIdToSlot = BuildSlotLookup();

        #region BEGIN Public
        /// <summary>Exact binary length of a Falcon BMS 4.35–4.38 <c>axismapping.dat</c> file.</summary>
        public const int ExpectedByteLength = 504;

        /// <summary>Gets all 30 Falcon BMS axis definitions in exact <c>axismapping.dat</c> slot order.</summary>
        public static IReadOnlyList<KeyValuePair<string, string>> Definitions => SlotDefinitions;

        /// <summary>Parses all bound axes from a 504-byte <c>axismapping.dat</c> buffer.</summary>
        public static IReadOnlyList<FalconBmsAxisBinding> Parse(ReadOnlySpan<byte> data)
        {
            if (data.Length < HeaderBytes + RecordBytes)
                return [];

            var slotCount = Math.Min(SlotDefinitions.Length, (data.Length - HeaderBytes) / RecordBytes);
            var bindings = new List<FalconBmsAxisBinding>();
            for (var slot = 0; slot < slotCount; slot++)
            {
                var offset = HeaderBytes + (slot * RecordBytes);
                var rawDevice = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset, 4));
                var rawAxis = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset + 4, 4));
                if (rawDevice < DeviceOffset || rawAxis < 0 || rawAxis >= CanonicalAxisKeys.Length)
                    continue;

                var deadzone = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset + 8, 4));
                var saturation = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(offset + 12, 4));
                var entry = SlotDefinitions[slot];
                bindings.Add(new FalconBmsAxisBinding(
                    slot,
                    entry.Key,
                    entry.Value,
                    rawDevice - DeviceOffset,
                    rawAxis,
                    CanonicalAxisKeys[rawAxis],
                    deadzone,
                    saturation));
            }
            return bindings;
        }

        /// <summary>Creates a blank 504-byte <c>axismapping.dat</c> buffer with all 30 axis slots unbound.</summary>
        public static byte[] CreateEmpty(int deviceCount = 0)
        {
            var buffer = new byte[ExpectedByteLength];
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(0, 4), -1);
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(20, 4), Math.Max(0, deviceCount));
            for (var slot = 0; slot < SlotDefinitions.Length; slot++)
            {
                var offset = HeaderBytes + (slot * RecordBytes);
                BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset, 4), -1);
                BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset + 4, 4), -1);
                BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset + 8, 4), 100);
                BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset + 12, 4), -1);
            }
            return buffer;
        }

        /// <summary>Returns a copy of <paramref name="data"/> with the specified axis slot bound to a device and DirectInput axis.</summary>
        public static byte[] WithAxisBinding(ReadOnlySpan<byte> data, string axisId, int deviceIndex, int directInputAxis)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(deviceIndex);
            if (directInputAxis < 0 || directInputAxis >= CanonicalAxisKeys.Length)
                throw new ArgumentOutOfRangeException(nameof(directInputAxis));
            if (!AxisIdToSlot.TryGetValue(axisId, out var slot))
                throw new ArgumentException("Unknown Falcon BMS axis identifier: " + axisId, nameof(axisId));

            var buffer = data.Length == ExpectedByteLength ? data.ToArray() : CreateEmpty(deviceIndex + 1);
            var offset = HeaderBytes + (slot * RecordBytes);
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset, 4), deviceIndex + DeviceOffset);
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset + 4, 4), directInputAxis);
            return buffer;
        }

        /// <summary>Returns a copy of <paramref name="data"/> with the specified axis slot unbound.</summary>
        public static byte[] WithoutAxisBinding(ReadOnlySpan<byte> data, string axisId)
        {
            if (!AxisIdToSlot.TryGetValue(axisId, out var slot))
                throw new ArgumentException("Unknown Falcon BMS axis identifier: " + axisId, nameof(axisId));

            var buffer = data.Length == ExpectedByteLength ? data.ToArray() : CreateEmpty();
            var offset = HeaderBytes + (slot * RecordBytes);
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset, 4), -1);
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset + 4, 4), -1);
            return buffer;
        }

        /// <summary>Re-indexes device ranks inside a 504-byte <c>axismapping.dat</c> buffer after adding or removing a controller.</summary>
        public static byte[] ReindexDevices(ReadOnlySpan<byte> data, Func<int, int?> mapDeviceIndex, int newDeviceCount)
        {
            ArgumentNullException.ThrowIfNull(mapDeviceIndex);
            if (data.Length != ExpectedByteLength)
                return [];

            var buffer = data.ToArray();
            var primaryRaw = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(0, 4));
            if (primaryRaw >= DeviceOffset)
            {
                var mappedPrimary = mapDeviceIndex(primaryRaw - DeviceOffset);
                BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(0, 4), mappedPrimary is { } idx ? idx + DeviceOffset : -1);
            }
            BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(20, 4), Math.Max(0, newDeviceCount));

            for (var slot = 0; slot < SlotDefinitions.Length; slot++)
            {
                var offset = HeaderBytes + (slot * RecordBytes);
                var rawDevice = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(offset, 4));
                if (rawDevice < DeviceOffset)
                    continue;
                var mapped = mapDeviceIndex(rawDevice - DeviceOffset);
                if (mapped is null)
                {
                    BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset, 4), -1);
                    BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset + 4, 4), -1);
                }
                else
                {
                    BinaryPrimitives.WriteInt32LittleEndian(buffer.AsSpan(offset, 4), mapped.Value + DeviceOffset);
                }
            }
            return buffer;
        }

        /// <summary>Tries to convert a canonical HEIMDALL axis key (for example, <c>JOY_X</c>) to a BMS DirectInput axis index.</summary>
        public static bool TryParseCanonicalAxis(string canonicalKey, out int directInputAxis) =>
            CanonicalAxisToIndex.TryGetValue(canonicalKey.Trim(), out directInputAxis);
        #endregion END Public

        #region BEGIN private helpers
        private static Dictionary<string, int> BuildSlotLookup()
        {
            var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < SlotDefinitions.Length; i++)
                map[SlotDefinitions[i].Key] = i;
            return map;
        }
        #endregion END private helpers
    }
}
