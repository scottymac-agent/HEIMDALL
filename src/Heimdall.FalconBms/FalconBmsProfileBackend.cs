using System.Globalization;
using System.Text.Json;
using Heimdall.Application;
using Heimdall.Application.Games;
using Heimdall.Application.Interfaces;
using Heimdall.Domain.MultiSim;

namespace Heimdall.FalconBms
{
    /// <summary>Native Falcon BMS 4.38+ profile backend preserving <c>.key</c> and <c>DeviceSorting.txt</c> files losslessly.</summary>
    public sealed class FalconBmsProfileBackend : SimProfileBackendBase, IGenericBindingEditor, IGenericFolderImporter, IGenericCompanionSourceLoader, IGenericBinaryExportProvider, INativeControllerCreator, ISimControllerRemoval, ISimDeviceReferenceMatcher
    {
        private const string EvidenceKey = "falcon-bms.v1";
        private static readonly string[] Slots = ["Primary", "Shifted"];
        private static readonly Dictionary<string, int> PovDirections = new(StringComparer.Ordinal)
        {
            ["U"] = 0, ["UR"] = 1, ["R"] = 2, ["DR"] = 3, ["D"] = 4, ["DL"] = 5, ["L"] = 6, ["UL"] = 7
        };

        #region BEGIN Public
        /// <inheritdoc/>
        public override string SimId => SimulatorCatalog.FalconBms.BackendId;

        /// <inheritdoc/>
        public override SimBackendCapabilities Capabilities { get; } =
            new(1, [BindingMode.Press, BindingMode.Hold], false, false, false);

        /// <inheritdoc/>
        public IReadOnlyList<string> AvailableSlots => Slots;

        /// <inheritdoc/>
        public string FolderImportDialogTitle => "Choose Falcon BMS User\\Config folder";

        /// <inheritdoc/>
        public string? DefaultImportFolder => null;

        /// <inheritdoc/>
        public IReadOnlyList<string> DiscoverProfileFiles(string folderPath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(folderPath);
            if (!Directory.Exists(folderPath))
                return [];

            return Directory.EnumerateFiles(folderPath, "*.key", SearchOption.TopDirectoryOnly)
                .OrderBy(path => Path.GetFileName(path).Contains("Auto", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                .ThenBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, string> ReadImportSources(string primaryFilePath)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(primaryFilePath);
            var sources = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                [Path.GetFileName(primaryFilePath)] = ReadSharedText(primaryFilePath)
            };

            var folder = Path.GetDirectoryName(primaryFilePath);
            if (string.IsNullOrWhiteSpace(folder))
                return sources;

            TryAddCompanionFile(sources, folder, "DeviceSorting.txt");
            TryAddCompanionFile(sources, folder, "Falcon BMS User.cfg");
            var axisPath = Path.Combine(folder, "axismapping.dat");
            if (File.Exists(axisPath))
                sources["axismapping.dat.base64"] = Convert.ToBase64String(File.ReadAllBytes(axisPath));
            return sources;
        }

        /// <inheritdoc/>
        public ProfileDocument AddNativeController(ProfileDocument profile, string nativeName, ControllerObservation? observation = null)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentException.ThrowIfNullOrWhiteSpace(nativeName);

            var evidence = ReadEvidence(profile);
            var existingDevices = BuildEffectiveDeviceEntries(evidence);
            var oldConfig = ParseUserConfig(evidence.UserConfigText, Math.Max(existingDevices.Count, 1));
            var doc = FalconBmsKeyParser.Parse(evidence.KeyText, oldConfig);

            var productGuid = observation?.Device.ProductGuid is { } prod && prod != Guid.Empty
                ? prod
                : Guid.NewGuid();
            var newIndex = existingDevices.Count;
            var updatedDevices = existingDevices
                .Append(new FalconBmsDeviceEntry(newIndex, productGuid, nativeName.Trim()))
                .ToArray();

            var newShift = updatedDevices.Length * oldConfig.ButtonsPerDevice;
            var updatedDoc = doc.ReindexDevices(i => i, newShift);
            var updatedSorting = FalconBmsDeviceSortingParser.Serialize(updatedDevices) + "\r\n";
            var updatedUserCfg = FalconBmsUserConfig.WithPinkyShiftMagnitude(evidence.UserConfigText, oldConfig.ButtonsPerDevice, newShift);
            var updatedAxisBase64 = ReindexAxisBase64(evidence.AxisMappingBase64, i => i, updatedDevices.Length);

            var updatedEvidence = evidence with
            {
                KeyText = updatedDoc.Serialize(),
                DeviceSortingText = updatedSorting,
                UserConfigText = updatedUserCfg,
                AxisMappingBase64 = updatedAxisBase64
            };
            return Project(updatedEvidence, profile.ProfileId, profile.Name);
        }

        /// <inheritdoc/>
        public SimControllerRemoval RemoveController(ProfileDocument profile, string logicalId)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentException.ThrowIfNullOrWhiteSpace(logicalId);

            if (!TryParseLogicalDeviceIndex(logicalId, out var removedIndex))
                throw new InvalidOperationException("Selected controller was not found in this Falcon BMS profile.");

            var evidence = ReadEvidence(profile);
            var existingDevices = BuildEffectiveDeviceEntries(evidence);
            if (removedIndex < 0 || removedIndex >= existingDevices.Count)
                throw new InvalidOperationException("Selected controller was not found in this Falcon BMS profile.");
            if (existingDevices.Count <= 1)
                throw new InvalidOperationException("A Falcon BMS profile must retain at least one controller. Use Delete to remove the entire profile.");

            var removedEntry = existingDevices[removedIndex];
            var oldConfig = ParseUserConfig(evidence.UserConfigText, existingDevices.Count);
            var doc = FalconBmsKeyParser.Parse(evidence.KeyText, oldConfig);

            var remainingEntries = new List<FalconBmsDeviceEntry>(existingDevices.Count - 1);
            var idRemap = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < existingDevices.Count; i++)
            {
                if (i == removedIndex) continue;
                var newIdx = remainingEntries.Count;
                var old = existingDevices[i];
                remainingEntries.Add(new FalconBmsDeviceEntry(newIdx, old.ProductGuid, old.DisplayName, old.RawLine));
                idRemap[LogicalDeviceId(i)] = LogicalDeviceId(newIdx);
            }

            int? MapIndex(int oldIdx) => oldIdx == removedIndex ? null : oldIdx > removedIndex ? oldIdx - 1 : oldIdx;

            var newShift = remainingEntries.Count * oldConfig.ButtonsPerDevice;
            var updatedDoc = doc.ReindexDevices(MapIndex, newShift);
            var updatedSorting = FalconBmsDeviceSortingParser.Serialize(remainingEntries) + "\r\n";
            var updatedUserCfg = FalconBmsUserConfig.WithPinkyShiftMagnitude(evidence.UserConfigText, oldConfig.ButtonsPerDevice, newShift);
            var updatedAxisBase64 = ReindexAxisBase64(evidence.AxisMappingBase64, MapIndex, remainingEntries.Count);

            var updatedEvidence = evidence with
            {
                KeyText = updatedDoc.Serialize(),
                DeviceSortingText = updatedSorting,
                UserConfigText = updatedUserCfg,
                AxisMappingBase64 = updatedAxisBase64,
                PovDeviceIndex = evidence.PovDeviceIndex is { } oldPov ? MapIndex(oldPov) : null
            };
            var updatedProfile = Project(updatedEvidence, profile.ProfileId, profile.Name);
            var summary = $"Remove controller: {removedEntry.DisplayName}\nRemoves {removedEntry.DisplayName} from DeviceSorting.txt and re-indexes remaining Falcon BMS DX buttons, Pinky Shift offset ({newShift}), and axis mappings.";
            return new SimControllerRemoval(updatedProfile, idRemap, summary);
        }

        /// <inheritdoc/>
        public bool Matches(PhysicalDeviceIdentity reference, DetectedDcsDevice observed)
        {
            ArgumentNullException.ThrowIfNull(reference);
            ArgumentNullException.ThrowIfNull(observed);

            var instanceId = reference.InstanceId?.Trim('{', '}');
            if (!string.IsNullOrWhiteSpace(instanceId) && Guid.TryParse(instanceId, out var refGuid))
            {
                if (refGuid == observed.ProductGuid || refGuid == observed.PhysicalGuid)
                    return true;
            }

            if (!string.IsNullOrWhiteSpace(reference.WindowsName) &&
                string.Equals(reference.WindowsName, observed.Name, StringComparison.OrdinalIgnoreCase))
                return true;

            return string.IsNullOrWhiteSpace(instanceId) || instanceId.StartsWith("bms:", StringComparison.OrdinalIgnoreCase);
        }

        /// <inheritdoc/>
        public override ProfileDocument Import(string contextId, IReadOnlyDictionary<string, string> sources, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(contextId);
            ArgumentNullException.ThrowIfNull(sources);
            cancellationToken.ThrowIfCancellationRequested();

            var keyEntry = sources.FirstOrDefault(pair =>
                pair.Key.EndsWith(".key", StringComparison.OrdinalIgnoreCase));
            if (string.IsNullOrWhiteSpace(keyEntry.Key))
                throw new InvalidDataException("Falcon BMS import requires a .key profile file (for example, BMS - Auto.key).");

            var sortingEntry = sources.FirstOrDefault(pair =>
                string.Equals(Path.GetFileName(pair.Key), "DeviceSorting.txt", StringComparison.OrdinalIgnoreCase));
            var userCfgEntry = sources.FirstOrDefault(pair =>
                string.Equals(Path.GetFileName(pair.Key), "Falcon BMS User.cfg", StringComparison.OrdinalIgnoreCase));
            var axisEntry = sources.FirstOrDefault(pair =>
                string.Equals(Path.GetFileName(pair.Key), "axismapping.dat.base64", StringComparison.OrdinalIgnoreCase));

            var evidence = new FalconBmsNativeEvidence(
                contextId,
                Path.GetFileName(keyEntry.Key),
                keyEntry.Value,
                sortingEntry.Key is null ? null : sortingEntry.Value,
                userCfgEntry.Key is null ? null : userCfgEntry.Value,
                axisEntry.Key is null ? null : axisEntry.Value);

            return Project(evidence);
        }

        /// <inheritdoc/>
        public override SimProfileExportPlan Export(ProfileDocument profile, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var evidence = ReadEvidence(profile);
                var files = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    [evidence.KeyFileName] = evidence.KeyText
                };
                if (!string.IsNullOrWhiteSpace(evidence.DeviceSortingText))
                    files["DeviceSorting.txt"] = evidence.DeviceSortingText;
                if (!string.IsNullOrWhiteSpace(evidence.UserConfigText))
                    files["Falcon BMS User.cfg"] = evidence.UserConfigText;
                return new(files, []);
            }
            catch (Exception error) when (error is InvalidOperationException or InvalidDataException)
            {
                return new(new Dictionary<string, string>(StringComparer.Ordinal), [new("BMS_EXPORT_INVALID", error.Message, true)]);
            }
        }

        /// <inheritdoc/>
        public IReadOnlyDictionary<string, byte[]> ExportBinaryFiles(ProfileDocument profile)
        {
            var evidence = ReadEvidence(profile);
            var axisBytes = DecodeAxisBytes(evidence.AxisMappingBase64);
            if (axisBytes.Length == 0)
                return new Dictionary<string, byte[]>(StringComparer.Ordinal);
            return new Dictionary<string, byte[]>(StringComparer.Ordinal)
            {
                ["axismapping.dat"] = axisBytes
            };
        }

        /// <inheritdoc/>
        public override ICommandCatalog GetCatalog(ProfileDocument profile)
        {
            var evidence = ReadEvidence(profile);
            var devices = ParseDevices(evidence.DeviceSortingText);
            var config = ParseUserConfig(evidence.UserConfigText, devices.Count);
            return new FalconBmsCommandCatalog(FalconBmsKeyParser.Parse(evidence.KeyText, config));
        }

        /// <inheritdoc/>
        public ISimNativeEdit CreateRebindEdit(string commandId, string slot, IReadOnlyList<string> canonicalKeys, BindingMode mode, string? logicalDeviceId = null)
        {
            ArgumentNullException.ThrowIfNull(canonicalKeys);
            if (canonicalKeys.Count == 0)
                throw new ArgumentException("At least one input key is required.", nameof(canonicalKeys));
            if (!FalconBmsCommandCatalog.TryParseCommandId(commandId, out var callback))
                throw new ArgumentException("Invalid Falcon BMS command identifier: " + commandId, nameof(commandId));

            return new FalconBmsNativeEdit(this, callback, slot, canonicalKeys[0], logicalDeviceId);
        }

        /// <inheritdoc/>
        public ISimNativeEdit CreateClearEdit(string commandId, string slot, string? logicalDeviceId = null)
        {
            if (!FalconBmsCommandCatalog.TryParseCommandId(commandId, out var callback))
                throw new ArgumentException("Invalid Falcon BMS command identifier: " + commandId, nameof(commandId));

            return new FalconBmsNativeEdit(this, callback, slot, null, logicalDeviceId);
        }

        /// <summary>Rebinds one Falcon BMS callback or axis to a DX button, POV hat, or axis slot and re-projects the profile losslessly.</summary>
        public ProfileDocument RebindAction(ProfileDocument profile, string callback, string slot, string canonicalKey, string? logicalDeviceId = null)
        {
            var evidence = ReadEvidence(profile);
            var devices = ParseDevices(evidence.DeviceSortingText);
            if (callback.StartsWith("axis:", StringComparison.Ordinal))
            {
                var axisId = callback["axis:".Length..];
                if (!FalconBmsAxisMapping.TryParseCanonicalAxis(canonicalKey, out var directInputAxis))
                    throw new ArgumentException("Unsupported Falcon BMS axis key: " + canonicalKey, nameof(canonicalKey));
                var deviceIndex = ResolveDeviceIndex(logicalDeviceId, devices);
                var currentBytes = DecodeAxisBytes(evidence.AxisMappingBase64);
                var updatedBytes = FalconBmsAxisMapping.WithAxisBinding(currentBytes, axisId, deviceIndex, directInputAxis);
                return Project(evidence with { AxisMappingBase64 = Convert.ToBase64String(updatedBytes) }, profile.ProfileId, profile.Name);
            }

            var config = ParseUserConfig(evidence.UserConfigText, Math.Max(devices.Count, 1));
            var doc = FalconBmsKeyParser.Parse(evidence.KeyText, config);
            var isShifted = string.Equals(slot, "Shifted", StringComparison.OrdinalIgnoreCase)
                || canonicalKey.EndsWith("+SHIFT", StringComparison.OrdinalIgnoreCase);

            var povDeviceIndex = evidence.PovDeviceIndex;
            FalconBmsKeyDocument updated;
            if (TryParseCanonicalPov(canonicalKey, out var povHatIndex, out var direction))
            {
                updated = doc.WithPovBinding(callback, povHatIndex, direction);
                if (TryParseLogicalDeviceIndex(logicalDeviceId, out var boundDeviceIndex))
                    povDeviceIndex = boundDeviceIndex;
            }
            else if (TryParseCanonicalButton(canonicalKey, out var buttonNumber))
            {
                var deviceIndex = ResolveDeviceIndex(logicalDeviceId, devices);
                if (isShifted && config.PinkyShiftMagnitude <= 0)
                    doc = FalconBmsKeyParser.Parse(evidence.KeyText, config with { PinkyShiftMagnitude = Math.Max(devices.Count, deviceIndex + 1) * config.ButtonsPerDevice });
                updated = doc.WithDxBinding(callback, deviceIndex, buttonNumber, isShifted);
            }
            else
            {
                throw new ArgumentException("Unsupported Falcon BMS input key: " + canonicalKey, nameof(canonicalKey));
            }

            return Project(evidence with { KeyText = updated.Serialize(), PovDeviceIndex = povDeviceIndex }, profile.ProfileId, profile.Name);
        }

        /// <summary>Clears any DX button, POV hat, or axis binding for the specified callback and slot losslessly.</summary>
        public ProfileDocument ClearAction(ProfileDocument profile, string callback, string slot, string? logicalDeviceId = null)
        {
            var evidence = ReadEvidence(profile);
            if (callback.StartsWith("axis:", StringComparison.Ordinal))
            {
                var axisId = callback["axis:".Length..];
                var currentBytes = DecodeAxisBytes(evidence.AxisMappingBase64);
                var updatedBytes = FalconBmsAxisMapping.WithoutAxisBinding(currentBytes, axisId);
                return Project(evidence with { AxisMappingBase64 = Convert.ToBase64String(updatedBytes) }, profile.ProfileId, profile.Name);
            }

            var devices = ParseDevices(evidence.DeviceSortingText);
            var config = ParseUserConfig(evidence.UserConfigText, devices.Count);
            var doc = FalconBmsKeyParser.Parse(evidence.KeyText, config);
            var wantShifted = string.Equals(slot, "Shifted", StringComparison.OrdinalIgnoreCase);
            var filterDevice = TryParseLogicalDeviceIndex(logicalDeviceId, out var parsedIdx) ? parsedIdx : (int?)null;

            var updated = doc;
            foreach (var dx in doc.DxBindings.Where(b =>
                string.Equals(b.Callback, callback, StringComparison.OrdinalIgnoreCase) &&
                b.IsShifted == wantShifted &&
                (filterDevice is null || b.DeviceIndex == filterDevice.Value)))
            {
                updated = updated.WithoutDxBinding(dx.DeviceIndex, dx.DeviceButtonNumber, dx.IsShifted, dx.IsRelease);
            }

            if (!wantShifted)
            {
                foreach (var pov in doc.PovBindings.Where(p => string.Equals(p.Callback, callback, StringComparison.OrdinalIgnoreCase)))
                    updated = updated.WithoutPovBinding(pov.PovHatIndex, pov.Direction);
            }

            return Project(evidence with { KeyText = updated.Serialize() }, profile.ProfileId, profile.Name);
        }
        #endregion END Public

        #region BEGIN private helpers
        private FalconBmsNativeEvidence ReadEvidence(ProfileDocument profile) =>
            ReadStrictEvidence<FalconBmsNativeEvidence>(
                profile, SimId, EvidenceKey,
                "Invalid Falcon BMS profile envelope.",
                "Falcon BMS native evidence is missing.");

        private ProfileDocument Project(FalconBmsNativeEvidence evidence, string? existingProfileId = null, string? existingName = null)
        {
            var parsedDevices = ParseDevices(evidence.DeviceSortingText);
            var config = ParseUserConfig(evidence.UserConfigText, Math.Max(parsedDevices.Count, 1));
            var doc = FalconBmsKeyParser.Parse(evidence.KeyText, config);
            var axisBindings = FalconBmsAxisMapping.Parse(DecodeAxisBytes(evidence.AxisMappingBase64));

            var deviceMap = parsedDevices.ToDictionary(d => d.Index);
            foreach (var dx in doc.DxBindings)
            {
                if (!deviceMap.ContainsKey(dx.DeviceIndex))
                {
                    deviceMap[dx.DeviceIndex] = new FalconBmsDeviceEntry(
                        dx.DeviceIndex,
                        Guid.Empty,
                        string.Create(CultureInfo.InvariantCulture, $"Controller {dx.DeviceIndex + 1}"));
                }
            }
            foreach (var axis in axisBindings)
            {
                if (!deviceMap.ContainsKey(axis.DeviceIndex))
                {
                    deviceMap[axis.DeviceIndex] = new FalconBmsDeviceEntry(
                        axis.DeviceIndex,
                        Guid.Empty,
                        string.Create(CultureInfo.InvariantCulture, $"Controller {axis.DeviceIndex + 1}"));
                }
            }
            if (deviceMap.Count == 0)
                deviceMap[0] = new FalconBmsDeviceEntry(0, Guid.Empty, "Primary Flight Controller");

            var logicalDevices = new Dictionary<int, LogicalDevice>();
            foreach (var entry in deviceMap.Values.OrderBy(d => d.Index))
            {
                var logicalId = LogicalDeviceId(entry.Index);
                logicalDevices[entry.Index] = new LogicalDevice
                {
                    LogicalId = logicalId,
                    ContextId = evidence.ContextId,
                    Identity = new PhysicalDeviceIdentity
                    {
                        InstanceId = entry.ProductGuid == Guid.Empty ? logicalId : "{" + entry.ProductGuid.ToString("D", CultureInfo.InvariantCulture).ToUpperInvariant() + "}",
                        WindowsName = entry.DisplayName,
                        VendorId = entry.VendorId ?? 0,
                        ProductId = entry.ProductId ?? 0,
                        SimSpecificIds = new Dictionary<string, string>(StringComparer.Ordinal)
                        {
                            ["bms.deviceIndex"] = entry.Index.ToString(CultureInfo.InvariantCulture),
                            ["bms.deviceName"] = entry.DisplayName
                        }
                    }
                };
            }

            foreach (var dx in doc.DxBindings)
            {
                var device = logicalDevices[dx.DeviceIndex];
                var modifiers = dx.IsShifted
                    ? new List<Modifier> { new() { Source = device.LogicalId, Value = "PINKY_SHIFT" } }
                    : new List<Modifier>();
                device.Buttons.Add(new ButtonBinding
                {
                    CommandId = FalconBmsCommandCatalog.CommandId(dx.Callback),
                    SourceButton = dx.InputKey,
                    Mode = dx.IsRelease ? BindingMode.Hold : BindingMode.Press,
                    Modifiers = modifiers,
                    SimSpecific = new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["bms.callback"] = dx.Callback,
                        ["bms.slot"] = dx.IsShifted ? "Shifted" : "Primary",
                        ["bms.globalButtonIndex"] = dx.GlobalButtonIndex
                    }
                });
            }

            var orderedDevices = logicalDevices.OrderBy(pair => pair.Key).Select(pair => pair.Value).ToList();
            var povDevice = ResolvePovOwnerDevice(evidence.PovDeviceIndex, axisBindings, logicalDevices, orderedDevices);
            foreach (var pov in doc.PovBindings)
            {
                povDevice.Buttons.Add(new ButtonBinding
                {
                    CommandId = FalconBmsCommandCatalog.CommandId(pov.Callback),
                    SourceButton = pov.InputKey,
                    Mode = BindingMode.Press,
                    SimSpecific = new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["bms.callback"] = pov.Callback,
                        ["bms.slot"] = "Primary",
                        ["bms.povHatIndex"] = pov.PovHatIndex,
                        ["bms.povDirection"] = pov.Direction
                    }
                });
            }

            foreach (var axis in axisBindings)
            {
                var device = logicalDevices[axis.DeviceIndex];
                device.Axes.Add(new AxisBinding
                {
                    CommandId = FalconBmsCommandCatalog.AxisCommandId(axis.AxisId),
                    SourceAxis = axis.CanonicalAxis,
                    SimSpecific = new Dictionary<string, object>(StringComparer.Ordinal)
                    {
                        ["bms.axisId"] = axis.AxisId,
                        ["bms.axisSlot"] = axis.SlotIndex,
                        ["bms.deadzone"] = axis.Deadzone,
                        ["bms.saturation"] = axis.Saturation
                    }
                });
            }

            var name = string.IsNullOrWhiteSpace(existingName) ? Path.GetFileNameWithoutExtension(evidence.KeyFileName) : existingName;
            return new ProfileDocument
            {
                SchemaVersion = 1,
                BackendId = SimId,
                BackendVersion = 1,
                ContextId = evidence.ContextId,
                ProfileId = string.IsNullOrWhiteSpace(existingProfileId)
                    ? "falcon-bms/" + evidence.ContextId + "/" + Path.GetFileNameWithoutExtension(evidence.KeyFileName)
                    : existingProfileId,
                Name = name,
                Devices = orderedDevices,
                Metadata = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["bms.keyFileName"] = evidence.KeyFileName
                },
                NativeData = new Dictionary<string, JsonElement>(StringComparer.Ordinal)
                {
                    [EvidenceKey] = JsonSerializer.SerializeToElement(evidence)
                }
            };
        }

        private static LogicalDevice ResolvePovOwnerDevice(
            int? explicitPovDeviceIndex,
            IReadOnlyList<FalconBmsAxisBinding> axisBindings,
            Dictionary<int, LogicalDevice> logicalDevices,
            List<LogicalDevice> orderedDevices)
        {
            if (explicitPovDeviceIndex is { } explicitIdx && logicalDevices.TryGetValue(explicitIdx, out var explicitDevice))
                return explicitDevice;

            var stickAxis = axisBindings.FirstOrDefault(a =>
                string.Equals(a.AxisId, "AXIS_PITCH", StringComparison.Ordinal) ||
                string.Equals(a.AxisId, "AXIS_ROLL", StringComparison.Ordinal));
            if (stickAxis is not null && logicalDevices.TryGetValue(stickAxis.DeviceIndex, out var stickDevice))
                return stickDevice;

            return orderedDevices[0];
        }

        private static string LogicalDeviceId(int index) =>
            string.Create(CultureInfo.InvariantCulture, $"bms:{index}");

        private static IReadOnlyList<FalconBmsDeviceEntry> ParseDevices(string? text) =>
            string.IsNullOrWhiteSpace(text) ? [] : FalconBmsDeviceSortingParser.Parse(text);

        private static FalconBmsUserConfig ParseUserConfig(string? text, int deviceCount) =>
            string.IsNullOrWhiteSpace(text)
                ? new FalconBmsUserConfig(128, deviceCount * 128)
                : FalconBmsUserConfig.Parse(text, deviceCount);

        private static int ResolveDeviceIndex(string? logicalDeviceId, IReadOnlyList<FalconBmsDeviceEntry> devices) =>
            TryParseLogicalDeviceIndex(logicalDeviceId, out var idx) ? idx : devices.Count > 0 ? devices[0].Index : 0;

        private static bool TryParseLogicalDeviceIndex(string? logicalDeviceId, out int index)
        {
            index = 0;
            if (string.IsNullOrWhiteSpace(logicalDeviceId) || !logicalDeviceId.StartsWith("bms:", StringComparison.Ordinal))
                return false;
            return int.TryParse(logicalDeviceId["bms:".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out index) && index >= 0;
        }

        private static bool TryParseCanonicalButton(string canonicalKey, out int buttonNumber)
        {
            buttonNumber = 0;
            var key = canonicalKey.Trim();
            if (key.EndsWith("+SHIFT", StringComparison.OrdinalIgnoreCase))
                key = key[..^"+SHIFT".Length];
            if (!key.StartsWith("JOY_BTN", StringComparison.OrdinalIgnoreCase))
                return false;
            return int.TryParse(key["JOY_BTN".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out buttonNumber) && buttonNumber >= 1;
        }

        private static bool TryParseCanonicalPov(string canonicalKey, out int povHatIndex, out int direction)
        {
            povHatIndex = 0;
            direction = 0;
            var key = canonicalKey.Trim().ToUpperInvariant();
            string rest;
            if (key.StartsWith("JOY_BTN_POV", StringComparison.Ordinal))
                rest = key["JOY_BTN_POV".Length..];
            else if (key.StartsWith("JOY_POV", StringComparison.Ordinal))
                rest = key["JOY_POV".Length..];
            else
                return false;

            var underscore = rest.IndexOf('_');
            if (underscore <= 0 || underscore >= rest.Length - 1)
                return false;
            if (!int.TryParse(rest[..underscore], NumberStyles.Integer, CultureInfo.InvariantCulture, out var oneBasedHat) || oneBasedHat < 1)
                return false;

            povHatIndex = oneBasedHat - 1;
            return PovDirections.TryGetValue(rest[(underscore + 1)..], out direction);
        }

        private static void TryAddCompanionFile(Dictionary<string, string> sources, string folder, string fileName)
        {
            var path = Path.Combine(folder, fileName);
            if (File.Exists(path))
                sources[fileName] = ReadSharedText(path);
        }

        private static byte[] DecodeAxisBytes(string? base64) =>
            string.IsNullOrWhiteSpace(base64) ? [] : Convert.FromBase64String(base64);

        private static string? ReindexAxisBase64(string? base64, Func<int, int?> mapDeviceIndex, int newDeviceCount)
        {
            var raw = DecodeAxisBytes(base64);
            if (raw.Length != FalconBmsAxisMapping.ExpectedByteLength)
                return base64;
            var updated = FalconBmsAxisMapping.ReindexDevices(raw, mapDeviceIndex, newDeviceCount);
            return updated.Length == 0 ? base64 : Convert.ToBase64String(updated);
        }

        private static List<FalconBmsDeviceEntry> BuildEffectiveDeviceEntries(FalconBmsNativeEvidence evidence)
        {
            var parsed = ParseDevices(evidence.DeviceSortingText);
            if (parsed.Count > 0)
                return parsed.ToList();

            var config = ParseUserConfig(evidence.UserConfigText, 1);
            var doc = FalconBmsKeyParser.Parse(evidence.KeyText, config);
            var maxIdx = doc.DxBindings.Select(b => b.DeviceIndex).DefaultIfEmpty(0).Max();
            var list = new List<FalconBmsDeviceEntry>(maxIdx + 1);
            for (var i = 0; i <= maxIdx; i++)
                list.Add(new FalconBmsDeviceEntry(i, Guid.Empty, string.Create(CultureInfo.InvariantCulture, $"Controller {i + 1}")));
            return list;
        }

        private static string ReadSharedText(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        #endregion END private helpers
    }
}
