using System.Globalization;

namespace Heimdall.FalconBms
{
    /// <summary>Represents a single ordered DirectInput controller entry in Falcon BMS <c>DeviceSorting.txt</c>.</summary>
    /// <param name="Index">Zero-based device rank determining the controller's DX button stride offset.</param>
    /// <param name="ProductGuid">DirectInput Product GUID (typically PIDVID format <c>{PPPPVVVV-0000-0000-0000-504944564944}</c>).</param>
    /// <param name="DisplayName">Human-readable DirectInput product name.</param>
    /// <param name="RawLine">Original line text preserved for lossless round-trip serialization.</param>
    public sealed record FalconBmsDeviceEntry(
        int Index,
        Guid ProductGuid,
        string DisplayName,
        string? RawLine = null)
    {
        private const string PidVidSuffix = "-0000-0000-0000-504944564944";

        #region BEGIN Public
        /// <summary>Gets the USB Vendor ID (VID) decoded from a DirectInput PIDVID product GUID, or null if non-PIDVID.</summary>
        public ushort? VendorId => TryDecodePidVid(ProductGuid, out var vid, out _) ? vid : null;

        /// <summary>Gets the USB Product ID (PID) decoded from a DirectInput PIDVID product GUID, or null if non-PIDVID.</summary>
        public ushort? ProductId => TryDecodePidVid(ProductGuid, out _, out var pid) ? pid : null;

        /// <summary>Formats this entry in canonical <c>DeviceSorting.txt</c> syntax.</summary>
        public string ToSortingLine() =>
            RawLine is { Length: > 0 }
                ? RawLine
                : string.Create(CultureInfo.InvariantCulture, $"{{{ProductGuid.ToString("D", CultureInfo.InvariantCulture).ToUpperInvariant()}}} \"{DisplayName}\"");
        #endregion END Public

        #region BEGIN private helpers
        private static bool TryDecodePidVid(Guid guid, out ushort vendorId, out ushort productId)
        {
            vendorId = 0;
            productId = 0;
            var text = guid.ToString("D", CultureInfo.InvariantCulture).ToUpperInvariant();
            if (!text.EndsWith(PidVidSuffix, StringComparison.Ordinal))
                return false;

            var pidHex = text.AsSpan(0, 4);
            var vidHex = text.AsSpan(4, 4);
            return ushort.TryParse(vidHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out vendorId)
                && ushort.TryParse(pidHex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out productId);
        }
        #endregion END private helpers
    }
}
