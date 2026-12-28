using Heimdall.Application;
using Heimdall.Application.Games;
using Heimdall.Domain.MultiSim;
using Heimdall.FalconBms;
using Heimdall.TestSupport;
using Xunit;

namespace Heimdall.Tests
{
    /// <summary>Verifies FalconBmsProfileBackend import, catalog projection, lossless rebind/clear edits, folder discovery, and export.</summary>
    public sealed class FalconBmsBackendTests
    {
        private const string SampleSorting =
            "{0412044F-0000-0000-0000-504944564944} \"Viper TQS\"\r\n" +
            "{0430044F-0000-0000-0000-504944564944} \"Ava [R] Viper\"\r\n";

        private const string SampleUserCfg =
            "set g_nButtonsPerDevice 128 // LAUNCHER OVERRIDE\r\n" +
            "set g_nHotasPinkyShiftMagnitude 256 // LAUNCHER OVERRIDE\r\n";

        private const string SampleKey =
            "SimDoNothing -1 0 0XFFFFFFFF 0 0 0 -1 \"======== 2.04 MANUAL TRIM ========\"\r\n" +
            "SimTrimNoseDown 309 0 0x57 6 0 0 1 \"TRIM: NOSE DN\"\r\n" +
            "AFBrakesOut 8 0 0x30 1 0 0 1 \"HOTAS: Speedbrake - OPEN\"\r\n" +
            "AFBrakesIn 8 0 0x31 1 0 0 1 \"HOTAS: Speedbrake - CLOSE\"\r\n" +
            "AFBrakesOut 8 8 -2 0 0x0 -1\r\n" +
            "SimTrimNoseDown 0 309 -3 0 0x0 -1\r\n";

        #region BEGIN Public
        /// <summary>Import projects devices, VID/PID metadata, DX and POV bindings, catalog commands, and exports losslessly.</summary>
        [Fact]
        public void Import_export_and_catalog_preserve_bms_sources_losslessly()
        {
            var backend = new FalconBmsProfileBackend();
            Assert.Equal(SimulatorCatalog.FalconBms.BackendId, backend.SimId);
            Assert.Equal(["Primary", "Shifted"], backend.AvailableSlots);
            Assert.NotEmpty(backend.FolderImportDialogTitle);
            Assert.Null(backend.DefaultImportFolder);

            var profile = backend.Import("f16", new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["BMS - Auto.key"] = SampleKey,
                ["DeviceSorting.txt"] = SampleSorting,
                ["Falcon BMS User.cfg"] = SampleUserCfg
            });

            Assert.Equal("falcon-bms", profile.BackendId);
            Assert.Equal("BMS - Auto", profile.Name);
            Assert.Equal(2, profile.Devices.Count);
            Assert.Equal("Viper TQS", profile.Devices[0].Identity?.WindowsName);
            Assert.Equal((ushort)0x044F, profile.Devices[0].Identity?.VendorId);
            Assert.Equal((ushort)0x0412, profile.Devices[0].Identity?.ProductId);
            Assert.Equal("bms:0", profile.Devices[0].LogicalId);

            var tqsButtons = profile.Devices[0].Buttons;
            Assert.Equal(2, tqsButtons.Count);
            Assert.Contains(tqsButtons, b => b.CommandId == "falcon-bms:AFBrakesOut" && b.SourceButton == "JOY_BTN9");
            Assert.Contains(tqsButtons, b => b.CommandId == "falcon-bms:SimTrimNoseDown" && b.SourceButton == "JOY_BTN_POV1_U");

            var catalog = backend.GetCatalog(profile);
            Assert.Equal("falcon-bms", catalog.SimId);
            Assert.Equal(33, catalog.Commands.Count);
            Assert.Contains(catalog.Commands, c => c.Id == "falcon-bms:AFBrakesOut" && c.DisplayName == "HOTAS: Speedbrake - OPEN");
            Assert.Contains(catalog.Commands, c => c.Id == "falcon-bms:axis:AXIS_PITCH" && c.Type == CommandType.Axis);

            var export = backend.Export(profile);
            Assert.Empty(export.Diagnostics);
            Assert.Equal(SampleKey, export.Files["BMS - Auto.key"]);
            Assert.Equal(SampleSorting, export.Files["DeviceSorting.txt"]);
        }

        /// <summary>Rebind and clear edits update regular DX, Pinky-shifted DX, and POV bindings while preserving untouched lines.</summary>
        [Fact]
        public void Rebind_and_clear_edits_roundtrip_dx_shifted_and_pov_bindings()
        {
            var backend = new FalconBmsProfileBackend();
            var profile = backend.Import("f16", new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["BMS - Auto.key"] = SampleKey,
                ["DeviceSorting.txt"] = SampleSorting,
                ["Falcon BMS User.cfg"] = SampleUserCfg
            });

            // Rebind shifted button on device bms:1 (Ava [R] Viper)
            var shiftedEdit = backend.CreateRebindEdit("falcon-bms:AFBrakesIn", "Shifted", ["JOY_BTN4"], BindingMode.Press, "bms:1");
            var withShifted = shiftedEdit.Apply(profile);
            var avaButtons = withShifted.Devices.Single(d => d.LogicalId == "bms:1").Buttons;
            Assert.Contains(avaButtons, b =>
                b.CommandId == "falcon-bms:AFBrakesIn" && b.SourceButton == "JOY_BTN4+SHIFT" && b.Modifiers.Count == 1);

            // Rebind POV direction R (JOY_BTN_POV1_R) and direction U via Warthog template key (JOY_POV1_U)
            var povEdit = backend.CreateRebindEdit("falcon-bms:SimTrimNoseDown", "Primary", ["JOY_BTN_POV1_R"], BindingMode.Press, "bms:0");
            var withPov = povEdit.Apply(withShifted);
            Assert.Contains(withPov.Devices[0].Buttons, b => b.SourceButton == "JOY_BTN_POV1_R");

            var warthogPovEdit = backend.CreateRebindEdit("falcon-bms:SimTrimNoseDown", "Primary", ["JOY_POV1_U"], BindingMode.Press, "bms:0");
            var withWarthogPov = warthogPovEdit.Apply(withPov);
            Assert.Contains(withWarthogPov.Devices[0].Buttons, b => b.SourceButton == "JOY_BTN_POV1_U");

            // Clear shifted binding
            var clearShifted = backend.CreateClearEdit("falcon-bms:AFBrakesIn", "Shifted", "bms:1");
            var cleared = clearShifted.Apply(withPov);
            Assert.DoesNotContain(cleared.Devices.Single(d => d.LogicalId == "bms:1").Buttons, b => b.CommandId == "falcon-bms:AFBrakesIn");

            // Clear POV binding
            var clearPov = backend.CreateClearEdit("falcon-bms:SimTrimNoseDown", "Primary", "bms:0");
            var clearedPov = clearPov.Apply(cleared);
            Assert.DoesNotContain(clearedPov.Devices[0].Buttons, b => b.CommandId == "falcon-bms:SimTrimNoseDown");
        }

        /// <summary>POV hat bindings project onto the bound non-zero flight stick device or Pitch/Roll axis owner, and survive device removal reindexing.</summary>
        [Fact]
        public void Pov_bindings_route_to_bound_non_zero_stick_and_pitch_roll_owner()
        {
            var backend = new FalconBmsProfileBackend();
            var profile = backend.Import("f16", new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["BMS - Auto.key"] = SampleKey,
                ["DeviceSorting.txt"] = SampleSorting,
                ["Falcon BMS User.cfg"] = SampleUserCfg
            });

            // Rebinding trim POV directions onto device bms:1 (Ava [R] Viper) routes POV projection to Devices[1], not Devices[0]
            var updated = backend.CreateRebindEdit("falcon-bms:SimTrimNoseDown", "Primary", ["JOY_POV1_U"], BindingMode.Press, "bms:1").Apply(profile);
            updated = backend.CreateRebindEdit("falcon-bms:AFBrakesOut", "Primary", ["JOY_POV1_D"], BindingMode.Press, "bms:1").Apply(updated);
            updated = backend.CreateRebindEdit("falcon-bms:AFBrakesIn", "Primary", ["JOY_POV1_L"], BindingMode.Press, "bms:1").Apply(updated);

            Assert.DoesNotContain(updated.Devices[0].Buttons, b => b.SourceButton.StartsWith("JOY_BTN_POV", StringComparison.Ordinal));
            Assert.Contains(updated.Devices[1].Buttons, b => b.CommandId == "falcon-bms:SimTrimNoseDown" && b.SourceButton == "JOY_BTN_POV1_U");
            Assert.Contains(updated.Devices[1].Buttons, b => b.CommandId == "falcon-bms:AFBrakesOut" && b.SourceButton == "JOY_BTN_POV1_D");
            Assert.Contains(updated.Devices[1].Buttons, b => b.CommandId == "falcon-bms:AFBrakesIn" && b.SourceButton == "JOY_BTN_POV1_L");

            // Removing device bms:0 remaps POV owner from 1 -> 0
            var removed = backend.RemoveController(updated, "bms:0");
            Assert.Single(removed.Profile.Devices);
            Assert.Contains(removed.Profile.Devices[0].Buttons, b => b.CommandId == "falcon-bms:SimTrimNoseDown" && b.SourceButton == "JOY_BTN_POV1_U");

            // Importing with AXIS_PITCH on bms:1 automatically routes POV bindings to Devices[1]
            var rawAxes = FalconBmsAxisMapping.CreateEmpty(2);
            rawAxes = FalconBmsAxisMapping.WithAxisBinding(rawAxes, "AXIS_PITCH", deviceIndex: 1, directInputAxis: 1);
            var withAxes = backend.Import("f16", new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["BMS - Auto.key"] = SampleKey,
                ["DeviceSorting.txt"] = SampleSorting,
                ["Falcon BMS User.cfg"] = SampleUserCfg,
                ["axismapping.dat.base64"] = Convert.ToBase64String(rawAxes)
            });
            Assert.DoesNotContain(withAxes.Devices[0].Buttons, b => b.SourceButton.StartsWith("JOY_BTN_POV", StringComparison.Ordinal));
            Assert.Contains(withAxes.Devices[1].Buttons, b => b.CommandId == "falcon-bms:SimTrimNoseDown" && b.SourceButton == "JOY_BTN_POV1_U");
        }

        /// <summary>Single-file .key import synthesizes devices, folder discovery prioritizes Auto .key files, and invalid inputs fail clearly.</summary>
        [Fact]
        public void Single_key_import_folder_discovery_and_validation_guards_behave_cleanly()
        {
            var backend = new FalconBmsProfileBackend();

            // Single .key without DeviceSorting.txt
            var single = backend.Import("f16", new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["BMS - Auto.key"] = "SimDoNothing -1 0 0XFFFFFFFF 0 0 0 -1 \"General\"\r\n"
            });
            Assert.Single(single.Devices);
            Assert.Equal("Primary Flight Controller", single.Devices[0].Identity?.WindowsName);

            // Missing .key file fails
            Assert.Throws<InvalidDataException>(() =>
                backend.Import("f16", new Dictionary<string, string>(StringComparer.Ordinal) { ["DeviceSorting.txt"] = SampleSorting }));

            // Invalid command/input guards
            Assert.Throws<ArgumentException>(() => backend.CreateRebindEdit("falcon-bms:AFBrakesOut", "Primary", [], BindingMode.Press));
            Assert.Throws<ArgumentException>(() => backend.CreateRebindEdit("invalid-id", "Primary", ["JOY_BTN1"], BindingMode.Press));
            Assert.Throws<ArgumentException>(() => backend.CreateClearEdit("invalid-id", "Primary"));
            Assert.Throws<ArgumentException>(() => backend.CreateRebindEdit("falcon-bms:AFBrakesOut", "Primary", ["NOT_A_KEY"], BindingMode.Press).Apply(single));
            Assert.Throws<ArgumentException>(() => backend.CreateRebindEdit("falcon-bms:AFBrakesOut", "Primary", ["JOY_BTN_POV1"], BindingMode.Press).Apply(single));
            Assert.Throws<ArgumentException>(() => backend.CreateRebindEdit("falcon-bms:AFBrakesOut", "Primary", ["JOY_BTN_POV0_U"], BindingMode.Press).Apply(single));
            Assert.Throws<ArgumentException>(() => backend.CreateRebindEdit("falcon-bms:AFBrakesOut", "Primary", ["JOY_BTN_POV1_X"], BindingMode.Press).Apply(single));

            // Shifted rebind on single-file profile without explicit User.cfg auto-computes PinkyShiftMagnitude
            var autoShifted = backend.CreateRebindEdit("falcon-bms:AFBrakesOut", "Shifted", ["JOY_BTN2+SHIFT"], BindingMode.Press).Apply(single);
            Assert.Contains(autoShifted.Devices[0].Buttons, b => b.SourceButton == "JOY_BTN2+SHIFT");

            // Invalid export envelope returns diagnostic instead of throwing
            var badProfile = new ProfileDocument { SchemaVersion = 1, ProfileId = "bad", BackendId = "other", BackendVersion = 1, ContextId = "f16", Name = "bad", Devices = [] };
            var failedExport = backend.Export(badProfile);
            Assert.Single(failedExport.Diagnostics);
            Assert.Equal("BMS_EXPORT_INVALID", failedExport.Diagnostics[0].Code);

            // Folder discovery prioritizes Auto .key files
            var tempDir = Path.Combine(Path.GetTempPath(), "heimdall-bms-discover-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                File.WriteAllText(Path.Combine(tempDir, "BMS - Full.key"), "");
                File.WriteAllText(Path.Combine(tempDir, "BMS - Auto.key"), "");
                File.WriteAllText(Path.Combine(tempDir, "notes.txt"), "");

                var discovered = backend.DiscoverProfileFiles(tempDir);
                Assert.Equal(2, discovered.Count);
                Assert.EndsWith("BMS - Auto.key", discovered[0], StringComparison.OrdinalIgnoreCase);
                Assert.Empty(backend.DiscoverProfileFiles(Path.Combine(tempDir, "missing")));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        /// <summary>ReadImportSources loads sibling DeviceSorting.txt and Falcon BMS User.cfg, and reference matching enables GameProfileSession linking and drawings.</summary>
        [Fact]
        public void Companion_source_loader_and_reference_matcher_enable_full_controller_linking_and_drawings()
        {
            var backend = new FalconBmsProfileBackend();
            var tempDir = Path.Combine(Path.GetTempPath(), "heimdall-bms-bundle-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var keyPath = Path.Combine(tempDir, "BMS - Auto.key");
                File.WriteAllText(keyPath, SampleKey);
                File.WriteAllText(Path.Combine(tempDir, "DeviceSorting.txt"), SampleSorting);
                File.WriteAllText(Path.Combine(tempDir, "Falcon BMS User.cfg"), SampleUserCfg);

                var sources = backend.ReadImportSources(keyPath);
                Assert.Equal(3, sources.Count);
                Assert.True(sources.ContainsKey("BMS - Auto.key"));
                Assert.True(sources.ContainsKey("DeviceSorting.txt"));
                Assert.True(sources.ContainsKey("Falcon BMS User.cfg"));

                var profile = backend.Import("f16", sources);
                Assert.Equal(2, profile.Devices.Count);
                Assert.Equal("Viper TQS", profile.Devices[0].Identity?.WindowsName);
                Assert.Equal("Ava [R] Viper", profile.Devices[1].Identity?.WindowsName);

                var tqsProductGuid = Guid.Parse("0412044F-0000-0000-0000-504944564944");
                var tqsPhysicalGuid = Guid.NewGuid();
                var observedTqs = new DetectedDcsDevice(tqsPhysicalGuid, "Viper TQS", true, ProductGuid: tqsProductGuid);
                var unrelated = new DetectedDcsDevice(Guid.NewGuid(), "Other Stick", true, ProductGuid: Guid.NewGuid());

                Assert.True(backend.Matches(profile.Devices[0].Identity!, observedTqs));
                Assert.False(backend.Matches(profile.Devices[0].Identity!, unrelated));
                Assert.True(backend.Matches(new PhysicalDeviceIdentity { InstanceId = "bms:0", WindowsName = "Controller 1" }, unrelated));

                var workspace = new GameWorkspace(1, Guid.NewGuid(), "BMS - Auto", profile, new());
                using var issuer = new OwnerLicenseTestIssuer();
                var session = new GameProfileSession(
                    backend, workspace, issuer.Policy, ["viper-tqs"],
                    () => [observedTqs], referenceMatcher: backend);
                session.ConnectController(tqsPhysicalGuid, null, "bms:0");
                session.ChangeDrawing("bms:0", "viper-tqs");
                Assert.Equal("viper-tqs", session.DrawingId("bms:0"));
                Assert.Equal(tqsPhysicalGuid, session.HardwarePin("bms:0")?.Device.PhysicalGuid);
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        /// <summary>axismapping.dat binary parser, companion import, projection, rebind, and clear edits work end-to-end.</summary>
        [Fact]
        public void AxisMapping_imports_projects_rebinds_and_clears_bms_axes()
        {
            var backend = new FalconBmsProfileBackend();
            var raw = FalconBmsAxisMapping.CreateEmpty(2);
            raw = FalconBmsAxisMapping.WithAxisBinding(raw, "AXIS_THROTTLE", deviceIndex: 0, directInputAxis: 2);
            raw = FalconBmsAxisMapping.WithAxisBinding(raw, "AXIS_PITCH", deviceIndex: 1, directInputAxis: 1);

            var parsed = FalconBmsAxisMapping.Parse(raw);
            Assert.Equal(2, parsed.Count);
            Assert.Contains(parsed, a => a.AxisId == "AXIS_THROTTLE" && a.DeviceIndex == 0 && a.CanonicalAxis == "JOY_Z");
            Assert.Contains(parsed, a => a.AxisId == "AXIS_PITCH" && a.DeviceIndex == 1 && a.CanonicalAxis == "JOY_Y");
            Assert.Empty(FalconBmsAxisMapping.Parse([1, 2, 3]));
            Assert.True(FalconBmsCommandCatalog.TryParseAxisCommandId("falcon-bms:axis:AXIS_PITCH", out var parsedAxisId));
            Assert.Equal("AXIS_PITCH", parsedAxisId);
            Assert.False(FalconBmsCommandCatalog.TryParseAxisCommandId("falcon-bms:AFBrakesOut", out _));

            var tempDir = Path.Combine(Path.GetTempPath(), "heimdall-bms-axis-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var keyPath = Path.Combine(tempDir, "BMS - Auto.key");
                File.WriteAllText(keyPath, SampleKey);
                File.WriteAllText(Path.Combine(tempDir, "DeviceSorting.txt"), SampleSorting);
                File.WriteAllBytes(Path.Combine(tempDir, "axismapping.dat"), raw);

                var sources = backend.ReadImportSources(keyPath);
                Assert.True(sources.ContainsKey("axismapping.dat.base64"));

                var profile = backend.Import("f16", sources);
                Assert.Contains(profile.Devices[0].Axes, a => a.CommandId == "falcon-bms:axis:AXIS_THROTTLE" && a.SourceAxis == "JOY_Z");
                Assert.Contains(profile.Devices[1].Axes, a => a.CommandId == "falcon-bms:axis:AXIS_PITCH" && a.SourceAxis == "JOY_Y");

                // Rebind Roll onto Ava [R] Viper JOY_X
                var withRoll = backend.CreateRebindEdit("falcon-bms:axis:AXIS_ROLL", "Primary", ["JOY_X"], BindingMode.Press, "bms:1").Apply(profile);
                Assert.Contains(withRoll.Devices[1].Axes, a => a.CommandId == "falcon-bms:axis:AXIS_ROLL" && a.SourceAxis == "JOY_X");

                // ExportBinaryFiles emits updated 504-byte axismapping.dat
                var binaryExport = backend.ExportBinaryFiles(withRoll);
                Assert.True(binaryExport.TryGetValue("axismapping.dat", out var exportedAxisBytes));
                Assert.Equal(FalconBmsAxisMapping.ExpectedByteLength, exportedAxisBytes.Length);
                Assert.Contains(FalconBmsAxisMapping.Parse(exportedAxisBytes), a => a.AxisId == "AXIS_ROLL" && a.DeviceIndex == 1 && a.CanonicalAxis == "JOY_X");

                // Profile without axismapping.dat exports empty binary map
                var noAxisProfile = backend.Import("f16", new Dictionary<string, string>(StringComparer.Ordinal) { ["BMS - Auto.key"] = SampleKey });
                Assert.Empty(backend.ExportBinaryFiles(noAxisProfile));

                // Clear Roll axis
                var clearedRoll = backend.CreateClearEdit("falcon-bms:axis:AXIS_ROLL", "Primary", "bms:1").Apply(withRoll);
                Assert.DoesNotContain(clearedRoll.Devices[1].Axes, a => a.CommandId == "falcon-bms:axis:AXIS_ROLL");

                // Guards
                Assert.Throws<ArgumentException>(() => backend.CreateRebindEdit("falcon-bms:axis:AXIS_ROLL", "Primary", ["JOY_BTN1"], BindingMode.Press, "bms:1").Apply(profile));
                Assert.Throws<ArgumentException>(() => FalconBmsAxisMapping.WithAxisBinding(raw, "AXIS_UNKNOWN", 0, 0));
                Assert.Throws<ArgumentException>(() => FalconBmsAxisMapping.WithoutAxisBinding(raw, "AXIS_UNKNOWN"));
                Assert.Throws<ArgumentOutOfRangeException>(() => FalconBmsAxisMapping.WithAxisBinding(raw, "AXIS_PITCH", 0, 9));
            }
            finally
            {
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }
        #endregion END Public
    }
}
