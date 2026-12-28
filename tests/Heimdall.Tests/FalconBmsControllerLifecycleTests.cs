using System.Buffers.Binary;
using Heimdall.Application;
using Heimdall.Application.Games;
using Heimdall.Application.Interfaces;
using Heimdall.Domain.MultiSim;
using Heimdall.FalconBms;
using Heimdall.TestSupport;
using Xunit;

namespace Heimdall.Tests
{
    /// <summary>Verifies adding and removing controllers in Falcon BMS re-indexes DeviceSorting.txt, DX buttons, Pinky Shift, and axismapping.dat cleanly.</summary>
    public sealed class FalconBmsControllerLifecycleTests
    {
        private const string SampleSorting =
            "{0412044F-0000-0000-0000-504944564944} \"Viper TQS\"\r\n" +
            "{0430044F-0000-0000-0000-504944564944} \"Ava [R] Viper\"\r\n";

        private const string SampleUserCfg =
            "set g_nButtonsPerDevice 128 // LAUNCHER OVERRIDE\r\n" +
            "set g_nHotasPinkyShiftMagnitude 256 // LAUNCHER OVERRIDE\r\n";

        private const string SampleKey =
            "SimDoNothing -1 0 0XFFFFFFFF 0 0 0 -1 \"======== 2.04 MANUAL TRIM ========\"\r\n" +
            "AFBrakesOut 8 0 0x30 1 0 0 1 \"HOTAS: Speedbrake - OPEN\"\r\n" +
            "AFBrakesIn 8 0 0x31 1 0 0 1 \"HOTAS: Speedbrake - CLOSE\"\r\n" +
            "SimTriggerFirstDetent 8 0 0x32 1 0 0 1 \"STICK: Trigger\"\r\n" +
            "AFBrakesOut 8 8 -2 0 0x0 -1\r\n" +
            "SimTriggerFirstDetent 128 8 -2 0 0x0 -1\r\n" +
            "AFBrakesIn 384 8 -2 0 0x0 -1\r\n"; // shifted Ava [R] Viper btn 1: 256 + 128 + 0 = 384

        #region BEGIN Public
        /// <summary>Adding a controller appends to DeviceSorting.txt, bumps PinkyShiftMagnitude, and shifts existing shifted DX bindings.</summary>
        [Fact]
        public void AddNativeController_appends_device_and_preserves_shifted_bindings()
        {
            var backend = new FalconBmsProfileBackend();
            var axisBytes = FalconBmsAxisMapping.CreateEmpty(2);
            BinaryPrimitives.WriteInt32LittleEndian(axisBytes.AsSpan(0, 4), 3); // Ava [R] Viper (idx 1 -> 1+2=3)
            axisBytes = FalconBmsAxisMapping.WithAxisBinding(axisBytes, "AXIS_THROTTLE", deviceIndex: 0, directInputAxis: 2);
            axisBytes = FalconBmsAxisMapping.WithAxisBinding(axisBytes, "AXIS_PITCH", deviceIndex: 1, directInputAxis: 1);

            var profile = backend.Import("f16", new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["BMS - Auto.key"] = SampleKey,
                ["DeviceSorting.txt"] = SampleSorting,
                ["Falcon BMS User.cfg"] = SampleUserCfg,
                ["axismapping.dat.base64"] = Convert.ToBase64String(axisBytes)
            });

            var rudderProd = Guid.Parse("b68f044f-0000-0000-0000-504944564944");
            var rudderObs = new ControllerObservation(new DetectedDcsDevice(Guid.NewGuid(), "T-Pendular-Rudder", true, ProductGuid: rudderProd), new(1, [], []));
            var withRudder = backend.AddNativeController(profile, "T-Pendular-Rudder", rudderObs);

            Assert.Equal(3, withRudder.Devices.Count);
            Assert.Equal("T-Pendular-Rudder", withRudder.Devices[2].Identity?.WindowsName);
            Assert.Equal("bms:2", withRudder.Devices[2].LogicalId);

            // Shifted binding on Ava [R] Viper (device 1, btn 1) must stay on device 1 btn 1 with new shift magnitude 384 -> global 512
            var avaShifted = withRudder.Devices[1].Buttons.Single(b => b.CommandId == "falcon-bms:AFBrakesIn");
            Assert.Equal("JOY_BTN1+SHIFT", avaShifted.SourceButton);
            Assert.Equal(512, avaShifted.SimSpecific["bms.globalButtonIndex"]);

            // Exported User.cfg reflects new shift magnitude 384 (3 * 128)
            var exported = backend.Export(withRudder);
            Assert.Contains("g_nHotasPinkyShiftMagnitude 384", exported.Files["Falcon BMS User.cfg"], StringComparison.Ordinal);
            Assert.Contains("T-Pendular-Rudder", exported.Files["DeviceSorting.txt"], StringComparison.Ordinal);

            // Exported axismapping.dat reflects deviceCount=3 and preserves Pitch on device 1
            var exportedAxis = backend.ExportBinaryFiles(withRudder)["axismapping.dat"];
            Assert.Equal(3, BinaryPrimitives.ReadInt32LittleEndian(exportedAxis.AsSpan(20, 4)));
            Assert.Contains(FalconBmsAxisMapping.Parse(exportedAxis), a => a.AxisId == "AXIS_PITCH" && a.DeviceIndex == 1);
        }

        /// <summary>Falcon BMS disallows controller removal so DeviceSorting.txt indices and global DX button numbers stay aligned with BMS Launcher.</summary>
        [Fact]
        public void FalconBms_disallows_controller_removal_to_preserve_device_sorting_indices()
        {
            var backend = new FalconBmsProfileBackend();
            Assert.False(typeof(ISimControllerRemoval).IsAssignableFrom(typeof(FalconBmsProfileBackend)));

            var profile = backend.Import("f16", new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["BMS - Auto.key"] = SampleKey,
                ["DeviceSorting.txt"] = SampleSorting,
                ["Falcon BMS User.cfg"] = SampleUserCfg
            });

            var avaProd = Guid.Parse("0430044f-0000-0000-0000-504944564944");
            var avaPhys = new DetectedDcsDevice(Guid.NewGuid(), "Ava [R] Viper", true, ProductGuid: avaProd);
            var workspace = new GameWorkspace(1, Guid.NewGuid(), "BMS Lifecycle", profile, new());
            using var issuer = new OwnerLicenseTestIssuer();
            var session = new GameProfileSession(backend, workspace, issuer.Policy, ["ava-base-f16c"], () => [avaPhys], referenceMatcher: backend);
            Assert.Throws<InvalidOperationException>(() => session.PreviewRemoveController("bms:0"));

            // Low-level ReindexDevices helpers still handle remapping and dropping indices cleanly
            var doc = FalconBmsKeyParser.Parse(SampleKey, new FalconBmsUserConfig(128, 256));
            var reindexedDoc = doc.ReindexDevices(i => i == 0 ? null : i - 1, 128);
            Assert.Equal(2, reindexedDoc.DxBindings.Count);
            Assert.Contains(reindexedDoc.DxBindings, b => b.Callback == "SimTriggerFirstDetent" && b.GlobalButtonIndex == 0);
            Assert.Contains(reindexedDoc.DxBindings, b => b.Callback == "AFBrakesIn" && b.GlobalButtonIndex == 128);

            var axisBytes = FalconBmsAxisMapping.CreateEmpty(2);
            BinaryPrimitives.WriteInt32LittleEndian(axisBytes.AsSpan(0, 4), 3);
            axisBytes = FalconBmsAxisMapping.WithAxisBinding(axisBytes, "AXIS_THROTTLE", deviceIndex: 0, directInputAxis: 2);
            axisBytes = FalconBmsAxisMapping.WithAxisBinding(axisBytes, "AXIS_PITCH", deviceIndex: 1, directInputAxis: 1);
            var reindexedAxes = FalconBmsAxisMapping.ReindexDevices(axisBytes, i => i == 0 ? null : i - 1, 1);
            Assert.Equal(2, BinaryPrimitives.ReadInt32LittleEndian(reindexedAxes.AsSpan(0, 4)));
            Assert.Single(FalconBmsAxisMapping.Parse(reindexedAxes));
        }

        /// <summary>Edge cases: adding a controller to a single-file .key profile without DeviceSorting.txt or User.cfg initializes both cleanly.</summary>
        [Fact]
        public void AddNativeController_initializes_sorting_and_user_cfg_when_absent()
        {
            var backend = new FalconBmsProfileBackend();
            var single = backend.Import("f16", new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["BMS - Auto.key"] = SampleKey
            });
            var added = backend.AddNativeController(single, "Extra Panel");
            Assert.Contains(added.Devices, d => d.Identity?.WindowsName == "Extra Panel");
            var exported = backend.Export(added);
            Assert.True(exported.Files.ContainsKey("DeviceSorting.txt"));
            Assert.True(exported.Files.ContainsKey("Falcon BMS User.cfg"));
            Assert.Empty(FalconBmsAxisMapping.ReindexDevices([1, 2], i => i, 1));
        }
        #endregion END Public
    }
}
