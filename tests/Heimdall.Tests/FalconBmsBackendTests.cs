using Heimdall.Application.Games;
using Heimdall.Domain.MultiSim;
using Heimdall.FalconBms;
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
            Assert.Equal(3, catalog.Commands.Count);
            Assert.Contains(catalog.Commands, c => c.Id == "falcon-bms:AFBrakesOut" && c.DisplayName == "HOTAS: Speedbrake - OPEN");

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

            // Rebind POV direction R
            var povEdit = backend.CreateRebindEdit("falcon-bms:SimTrimNoseDown", "Primary", ["JOY_BTN_POV1_R"], BindingMode.Press, "bms:0");
            var withPov = povEdit.Apply(withShifted);
            Assert.Contains(withPov.Devices[0].Buttons, b => b.SourceButton == "JOY_BTN_POV1_R");

            // Clear shifted binding
            var clearShifted = backend.CreateClearEdit("falcon-bms:AFBrakesIn", "Shifted", "bms:1");
            var cleared = clearShifted.Apply(withPov);
            Assert.DoesNotContain(cleared.Devices.Single(d => d.LogicalId == "bms:1").Buttons, b => b.CommandId == "falcon-bms:AFBrakesIn");

            // Clear POV binding
            var clearPov = backend.CreateClearEdit("falcon-bms:SimTrimNoseDown", "Primary", "bms:0");
            var clearedPov = clearPov.Apply(cleared);
            Assert.DoesNotContain(clearedPov.Devices[0].Buttons, b => b.CommandId == "falcon-bms:SimTrimNoseDown");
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
        #endregion END Public
    }
}
