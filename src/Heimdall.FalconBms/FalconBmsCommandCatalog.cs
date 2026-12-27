using System.Globalization;
using Heimdall.Application.Games;
using Heimdall.Domain.MultiSim;

namespace Heimdall.FalconBms
{
    /// <summary>Command catalog projected from a parsed Falcon BMS <c>.key</c> document.</summary>
    public sealed class FalconBmsCommandCatalog : CommandCatalogBase
    {
        private readonly IReadOnlyList<SimCommand> _commands;

        /// <summary>Builds a command catalog from the callback entries in <paramref name="document"/>.</summary>
        public FalconBmsCommandCatalog(FalconBmsKeyDocument document)
        {
            ArgumentNullException.ThrowIfNull(document);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var commands = new List<SimCommand>(document.Catalog.Count);

            foreach (var entry in document.Catalog)
            {
                if (!seen.Add(entry.Callback))
                    continue;
                commands.Add(new SimCommand
                {
                    Id = CommandId(entry.Callback),
                    DisplayName = string.IsNullOrWhiteSpace(entry.Description) ? entry.Callback : entry.Description,
                    Category = string.IsNullOrWhiteSpace(entry.Section) ? "General" : entry.Section,
                    Type = CommandType.Button,
                    Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["bms.callback"] = entry.Callback,
                        ["bms.soundId"] = entry.SoundId.ToString(CultureInfo.InvariantCulture)
                    }
                });
            }

            foreach (var (axisId, displayName) in FalconBmsAxisMapping.Definitions)
            {
                commands.Add(new SimCommand
                {
                    Id = AxisCommandId(axisId),
                    DisplayName = displayName,
                    Category = "Axes",
                    Type = CommandType.Axis,
                    Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["bms.axisId"] = axisId
                    }
                });
            }

            _commands = commands
                .OrderBy(c => c.Category, StringComparer.Ordinal)
                .ThenBy(c => c.DisplayName, StringComparer.Ordinal)
                .ToArray();
        }

        #region BEGIN Public
        /// <inheritdoc/>
        public override string SimId => SimulatorCatalog.FalconBms.BackendId;

        /// <inheritdoc/>
        public override IReadOnlyList<SimCommand> Commands => _commands;

        /// <summary>Builds a stable scoped command identifier from a Falcon BMS callback name.</summary>
        public static string CommandId(string callback) => "falcon-bms:" + callback;

        /// <summary>Builds a stable scoped command identifier for a Falcon BMS axis.</summary>
        public static string AxisCommandId(string axisId) => "falcon-bms:axis:" + axisId;

        /// <summary>Extracts the native Falcon BMS axis identifier from an axis command identifier.</summary>
        public static bool TryParseAxisCommandId(string commandId, out string axisId)
        {
            axisId = string.Empty;
            if (string.IsNullOrWhiteSpace(commandId) || !commandId.StartsWith("falcon-bms:axis:", StringComparison.Ordinal))
                return false;
            axisId = commandId["falcon-bms:axis:".Length..].Trim();
            return axisId.Length > 0;
        }

        /// <summary>Extracts the native Falcon BMS callback name from a scoped command identifier.</summary>
        public static bool TryParseCommandId(string commandId, out string callback)
        {
            callback = string.Empty;
            if (string.IsNullOrWhiteSpace(commandId) || !commandId.StartsWith("falcon-bms:", StringComparison.Ordinal))
                return false;
            callback = commandId["falcon-bms:".Length..].Trim();
            return callback.Length > 0;
        }
        #endregion END Public
    }
}
