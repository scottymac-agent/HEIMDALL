using Heimdall.FalconBms;
using Xunit;

namespace Heimdall.Tests
{
    /// <summary>Verifies Falcon BMS 4.38 DeviceSorting.txt, User.cfg, and .key parsing and lossless round-trip serialization.</summary>
    public sealed class FalconBmsParserTests
    {
        private const string SampleDeviceSorting = """
            {010F3F3A-0000-0000-0000-504944564944} "OnYourTwelve F-14 PDCP"
            {B353044F-0000-0000-0000-504944564944} "F16 MFD 3"
            {B352044F-0000-0000-0000-504944564944} "F16 MFD 2"
            {B68F044F-0000-0000-0000-504944564944} "T-Pendular-Rudder"
            {BF064098-0000-0000-0000-504944564944} "WINCTRL ViperAce ICP"
            {BF054098-0000-0000-0000-504944564944} "WINCTRL CarrierAce PTO 2"
            {0128231D-0000-0000-0000-504944564944} "VKBSim Gunfighter F14"
            {B351044F-0000-0000-0000-504944564944} "F16 MFD 1"
            {1000346E-0000-0000-0000-504944564944} "MOZA AB9 FFB Base"
            {0412044F-0000-0000-0000-504944564944} "Viper TQS"
            {0430044F-0000-0000-0000-504944564944} "Ava [R] Viper"
            """;

        private const string SampleUserCfg = """
            // LAUNCHER OVERRIDES BEGIN HERE - DO NOT EDIT OR ADD BELOW THIS LINE
            set g_nButtonsPerDevice 128 // LAUNCHER OVERRIDE
            set g_nHotasPinkyShiftMagnitude 1408 // LAUNCHER OVERRIDE
            set g_bExportRTTTextures 0 // LAUNCHER OVERRIDE
            """;

        private const string SampleKeyFile =
            "#===================================================================================\r\n" +
            "SimDoNothing -1 0 0XFFFFFFFF 0 0 0 -1 \"======== 2.04     MANUAL TRIM PANEL ========\"\r\n" +
            "SimTrimNoseDown 309 0 0x57 6 0 0 1 \"TRIM: PITCH TRIM Wheel - NOSE DN\"\r\n" +
            "SimTrimRollRight 309 0 0x44 5 0 0 1 \"TRIM: ROLL TRIM Wheel - R WING DN\"\r\n" +
            "SimCBEOSB_1L 8 0 0XFFFFFFFF 0 0 0 1 \"LMFD: OSB-1\"\r\n" +
            "AFBrakesOut 8 0 0x30 1 0 0 1 \"HOTAS: Speedbrake - OPEN\"\r\n" +
            "DEV_OTWToggleLocationDisplay -1 0 0X3B 0 0X2E 4 -2 \"DEV: Location Display - Toggle\"\r\n" +
            "SimCBEOSB_1L 896 8 -2 0 0x0 -1\r\n" +
            "SimCBEOSB_2L 897 8 -2 0 0x0 -1\r\n" +
            "AFBrakesOut 1160 8 -2 0 0x0 -1\r\n" +
            "AFBrakesIn 1161 8 -2 0x42 0x0 -1\r\n" +
            "SimTrimNoseDown 0 309 -3 0 0x0 -1\r\n" +
            "SimTrimRollRight 0 309 -3 2 0x0 -1\r\n" +
            "SimTrimNoseUp 0 309 -3 4 0x0 -1\r\n" +
            "SimTrimRollLeft 0 309 -3 6 0x0 -1\r\n";

        #region BEGIN Public
        /// <summary>DeviceSortingParser decodes ordered PIDVID entries, VID/PID hex pairs, and serializes losslessly.</summary>
        [Fact]
        public void DeviceSortingParser_parses_ordered_devices_and_decodes_pidvid()
        {
            var devices = FalconBmsDeviceSortingParser.Parse(SampleDeviceSorting);
            Assert.Equal(11, devices.Count);

            var mfd1 = devices[7];
            Assert.Equal("F16 MFD 1", mfd1.DisplayName);
            Assert.Equal((ushort)0x044F, mfd1.VendorId);
            Assert.Equal((ushort)0xB351, mfd1.ProductId);

            var tqs = devices[9];
            Assert.Equal("Viper TQS", tqs.DisplayName);
            Assert.Equal((ushort)0x044F, tqs.VendorId);
            Assert.Equal((ushort)0x0412, tqs.ProductId);

            var ava = devices[10];
            Assert.Equal("Ava [R] Viper", ava.DisplayName);
            Assert.Equal((ushort)0x044F, ava.VendorId);
            Assert.Equal((ushort)0x0430, ava.ProductId);

            var nonPidVid = new FalconBmsDeviceEntry(0, Guid.Parse("11111111-2222-3333-4444-555555555555"), "Custom");
            Assert.Null(nonPidVid.VendorId);
            Assert.Null(nonPidVid.ProductId);
            Assert.Equal("{11111111-2222-3333-4444-555555555555} \"Custom\"", nonPidVid.ToSortingLine());

            var roundTripped = FalconBmsDeviceSortingParser.Serialize(devices);
            Assert.Equal(11, FalconBmsDeviceSortingParser.Parse(roundTripped).Count);
        }

        /// <summary>UserConfig parses launcher overrides and falls back to deviceCount * ButtonsPerDevice when shift magnitude is absent.</summary>
        [Fact]
        public void UserConfig_parses_stride_and_pinky_shift_magnitude()
        {
            var parsed = FalconBmsUserConfig.Parse(SampleUserCfg);
            Assert.Equal(128, parsed.ButtonsPerDevice);
            Assert.Equal(1408, parsed.PinkyShiftMagnitude);

            var fallback = FalconBmsUserConfig.Parse("set g_nButtonsPerDevice 32 // custom", deviceCount: 5);
            Assert.Equal(32, fallback.ButtonsPerDevice);
            Assert.Equal(160, fallback.PinkyShiftMagnitude);
        }

        /// <summary>KeyParser separates catalog lines from DX (-2) and POV (-3) bindings and preserves exact round-trip text.</summary>
        [Fact]
        public void KeyParser_parses_catalog_dx_buttons_pov_hats_and_roundtrips_losslessly()
        {
            var config = FalconBmsUserConfig.Parse(SampleUserCfg);
            var doc = FalconBmsKeyParser.Parse(SampleKeyFile, config);

            Assert.Equal(SampleKeyFile, doc.Serialize());
            Assert.Equal("\r\n", doc.LineEnding);
            Assert.True(doc.HasTrailingNewline);

            // Catalog includes DEV line (with -2 visibility flag + quoted description) without confusing it for a DX button
            Assert.Equal(5, doc.Catalog.Count);
            Assert.Contains(doc.Catalog, c => c.Callback == "DEV_OTWToggleLocationDisplay");
            Assert.Equal("2.04     MANUAL TRIM PANEL", doc.Catalog[0].Section);

            // DX button bindings (-2)
            Assert.Equal(4, doc.DxBindings.Count);
            var mfdBtn1 = doc.DxBindings[0];
            Assert.Equal("SimCBEOSB_1L", mfdBtn1.Callback);
            Assert.Equal(7, mfdBtn1.DeviceIndex);
            Assert.Equal(1, mfdBtn1.DeviceButtonNumber);
            Assert.False(mfdBtn1.IsShifted);
            Assert.False(mfdBtn1.IsRelease);
            Assert.Equal("JOY_BTN1", mfdBtn1.InputKey);

            var tqsBtn9 = doc.DxBindings[2];
            Assert.Equal("AFBrakesOut", tqsBtn9.Callback);
            Assert.Equal(9, tqsBtn9.DeviceIndex);
            Assert.Equal(9, tqsBtn9.DeviceButtonNumber);
            Assert.Equal("JOY_BTN9", tqsBtn9.InputKey);

            var tqsBtn10Release = doc.DxBindings[3];
            Assert.True(tqsBtn10Release.IsRelease);
            Assert.Equal(10, tqsBtn10Release.DeviceButtonNumber);

            // POV hat bindings (-3)
            Assert.Equal(4, doc.PovBindings.Count);
            Assert.Equal("JOY_BTN_POV1_U", doc.PovBindings[0].InputKey);
            Assert.Equal("JOY_BTN_POV1_R", doc.PovBindings[1].InputKey);
            Assert.Equal("JOY_BTN_POV1_D", doc.PovBindings[2].InputKey);
            Assert.Equal("JOY_BTN_POV1_L", doc.PovBindings[3].InputKey);
        }

        /// <summary>KeyDocument supports adding, replacing, and removing regular, Pinky-shifted DX, and POV bindings losslessly.</summary>
        [Fact]
        public void KeyDocument_edits_dx_shifted_and_pov_bindings_without_corrupting_other_lines()
        {
            var config = FalconBmsUserConfig.Parse(SampleUserCfg);
            var doc = FalconBmsKeyParser.Parse(SampleKeyFile, config);

            // Replace existing DX slot in place
            var replaced = doc.WithDxBinding("AFBrakesIn", deviceIndex: 9, deviceButtonNumber: 9);
            Assert.Equal(4, replaced.DxBindings.Count);
            Assert.Equal("AFBrakesIn", replaced.DxBindings.Single(b => b.GlobalButtonIndex == 1160).Callback);

            // Add a Pinky-shifted DX binding (1408 + 10*128 + 0 = 2688 -> Ava [R] Viper Button 1 Shifted)
            var withShift = replaced.WithDxBinding("SimTriggerFirstDetent", deviceIndex: 10, deviceButtonNumber: 1, isShifted: true);
            var shifted = withShift.DxBindings.Single(b => b.IsShifted);
            Assert.Equal(2688, shifted.GlobalButtonIndex);
            Assert.Equal(10, shifted.DeviceIndex);
            Assert.Equal(1, shifted.DeviceButtonNumber);
            Assert.Equal("JOY_BTN1+SHIFT", shifted.InputKey);

            // Remove the shifted binding
            var removedShift = withShift.WithoutDxBinding(deviceIndex: 10, deviceButtonNumber: 1, isShifted: true);
            Assert.DoesNotContain(removedShift.DxBindings, b => b.IsShifted);

            // Replace and remove POV binding + verify diagonal POV naming
            var withDiagPov = removedShift.WithPovBinding("SimTrimNoseDown", povHatIndex: 0, direction: 1);
            Assert.Equal("JOY_BTN_POV1_UR", withDiagPov.PovBindings.Single(p => p.Direction == 1).InputKey);
            var removedPov = withDiagPov.WithoutPovBinding(povHatIndex: 0, direction: 1);
            Assert.Equal(4, removedPov.PovBindings.Count);

            // Validation guards
            Assert.Throws<ArgumentOutOfRangeException>(() => doc.ComputeGlobalButtonIndex(-1, 1));
            Assert.Throws<ArgumentOutOfRangeException>(() => doc.ComputeGlobalButtonIndex(0, 129));
            Assert.Throws<InvalidOperationException>(() =>
                FalconBmsKeyParser.Parse("", FalconBmsUserConfig.Default).ComputeGlobalButtonIndex(0, 1, isShifted: true));
            Assert.Throws<ArgumentOutOfRangeException>(() => doc.WithPovBinding("SimTrimNoseDown", 0, 8));
        }

        /// <summary>Edge cases: empty inputs, malformed lines, no-op removals, in-place POV replace, and all POV compass directions.</summary>
        [Fact]
        public void Parsers_and_document_handle_edge_cases_and_all_pov_directions()
        {
            var sorting = FalconBmsDeviceSortingParser.Parse("# comment\n\nnot-a-guid\n{not-valid} \"X\"\n{11111111-1111-1111-1111-111111111111} \n{11111111-1111-1111-1111-111111111111} UnquotedStick\n");
            Assert.Single(sorting);
            Assert.Equal("UnquotedStick", sorting[0].DisplayName);

            var emptyDoc = FalconBmsKeyParser.Parse("");
            Assert.Equal(string.Empty, emptyDoc.Serialize());
            Assert.Same(emptyDoc, emptyDoc.WithoutDxBinding(0, 1));
            Assert.Same(emptyDoc, emptyDoc.WithoutPovBinding(0, 0));

            var config = FalconBmsUserConfig.Parse("ignored\nset g_nButtonsPerDevice invalid\nset other 123\n");
            Assert.Equal(128, config.ButtonsPerDevice);

            var doc = FalconBmsKeyParser.Parse("short \"quote\"\nmalformed 1 2 3 4 5 6\nSimA x 8 -2 0 0x0 -1\nSimTrimNoseDown 0 309 -3 0 0x0 -1");
            Assert.False(doc.HasTrailingNewline);
            var replacedPov = doc.WithPovBinding("SimTrimNoseUp", 0, 0);
            Assert.Equal("SimTrimNoseUp", replacedPov.PovBindings.Single().Callback);

            Assert.Equal("JOY_BTN_POV1_DR", new FalconBmsPovBinding("A", 0, 3, -1).InputKey);
            Assert.Equal("JOY_BTN_POV1_DL", new FalconBmsPovBinding("A", 0, 5, -1).InputKey);
            Assert.Equal("JOY_BTN_POV1_UL", new FalconBmsPovBinding("A", 0, 7, -1).InputKey);
            Assert.Equal("JOY_BTN_POV1_9", new FalconBmsPovBinding("A", 0, 9, -1).InputKey);
        }
        #endregion END Public
    }
}
