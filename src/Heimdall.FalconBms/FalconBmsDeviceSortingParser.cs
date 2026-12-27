namespace Heimdall.FalconBms
{
    /// <summary>Parses and serializes Falcon BMS <c>DeviceSorting.txt</c> hardware order files.</summary>
    public static class FalconBmsDeviceSortingParser
    {
        #region BEGIN Public
        /// <summary>Parses ordered DirectInput device entries from <c>DeviceSorting.txt</c>.</summary>
        public static IReadOnlyList<FalconBmsDeviceEntry> Parse(string text)
        {
            ArgumentNullException.ThrowIfNull(text);
            var entries = new List<FalconBmsDeviceEntry>();
            foreach (var rawLine in text.Split('\n'))
            {
                var line = rawLine.TrimEnd('\r').Trim();
                if (line.Length == 0 || line.StartsWith('#'))
                    continue;

                if (TryParseEntry(line, entries.Count, out var entry))
                    entries.Add(entry);
            }
            return entries;
        }

        /// <summary>Serializes device entries back into <c>DeviceSorting.txt</c> format using CRLF line endings.</summary>
        public static string Serialize(IEnumerable<FalconBmsDeviceEntry> entries)
        {
            ArgumentNullException.ThrowIfNull(entries);
            return string.Join("\r\n", entries.Select(e => e.ToSortingLine()));
        }
        #endregion END Public

        #region BEGIN private helpers
        private static bool TryParseEntry(string line, int index, out FalconBmsDeviceEntry entry)
        {
            entry = null!;
            var openBrace = line.IndexOf('{');
            var closeBrace = line.IndexOf('}');
            if (openBrace < 0 || closeBrace <= openBrace)
                return false;

            var guidSpan = line.AsSpan(openBrace + 1, closeBrace - openBrace - 1);
            if (!Guid.TryParseExact(guidSpan, "D", out var guid))
                return false;

            var rest = line[(closeBrace + 1)..].Trim();
            var name = rest.Length >= 2 && rest[0] == '"' && rest[^1] == '"'
                ? rest[1..^1]
                : rest;
            if (string.IsNullOrWhiteSpace(name))
                return false;

            entry = new FalconBmsDeviceEntry(index, guid, name, line);
            return true;
        }
        #endregion END private helpers
    }
}
