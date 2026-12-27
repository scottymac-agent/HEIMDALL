using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Heimdall.App.Games;
using Heimdall.Application;
using Heimdall.Application.Games;
using Heimdall.FalconBms;
using Heimdall.Infrastructure;
using Heimdall.TestSupport;

namespace Heimdall.App.Smoke
{
    /// <summary>Verifies Falcon BMS companion-file import, physical linking, 30-axis projection, GenericGameWorkspaceWindow, and binary export.</summary>
    public static class FalconBmsWorkspaceSmoke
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
            "AFBrakesOut 8 8 -2 0 0x0 -1\r\n" +
            "SimTrimNoseDown 0 309 -3 0 0x0 -1\r\n";

        #region BEGIN Public
        /// <summary>Runs the Falcon BMS workspace smoke scenario end-to-end.</summary>
        public static void Verify()
        {
            var previous = EditionAccess.Policy;
            var root = Path.Combine(Path.GetTempPath(), "heimdall-bms-smoke-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            using var issuer = new OwnerLicenseTestIssuer();
            try
            {
                EditionAccess.SetForTests(issuer.Policy);
                VerifyWorkspaceAndExport(root, issuer.Policy);
            }
            finally
            {
                EditionAccess.SetForTests(previous);
                if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            }
        }
        #endregion END Public

        #region BEGIN private helpers
        private static void VerifyWorkspaceAndExport(string root, EditionPolicy policy)
        {
            var configDir = Path.Combine(root, "Config");
            Directory.CreateDirectory(configDir);
            var keyPath = Path.Combine(configDir, "BMS - Auto.key");
            File.WriteAllText(keyPath, SampleKey);
            File.WriteAllText(Path.Combine(configDir, "DeviceSorting.txt"), SampleSorting);
            File.WriteAllText(Path.Combine(configDir, "Falcon BMS User.cfg"), SampleUserCfg);
            var axisBytes = FalconBmsAxisMapping.CreateEmpty(2);
            axisBytes = FalconBmsAxisMapping.WithAxisBinding(axisBytes, "AXIS_THROTTLE", deviceIndex: 0, directInputAxis: 2);
            axisBytes = FalconBmsAxisMapping.WithAxisBinding(axisBytes, "AXIS_PITCH", deviceIndex: 1, directInputAxis: 1);
            File.WriteAllBytes(Path.Combine(configDir, "axismapping.dat"), axisBytes);

            var tqsProd = Guid.Parse("0412044f-0000-0000-0000-504944564944");
            var avaProd = Guid.Parse("0430044f-0000-0000-0000-504944564944");
            var tqs = new DetectedDcsDevice(Guid.NewGuid(), "Viper TQS", true, ProductGuid: tqsProd);
            var ava = new DetectedDcsDevice(Guid.NewGuid(), "Ava [R] Viper", true, ProductGuid: avaProd);

            var backend = new FalconBmsProfileBackend();
            var sources = backend.ReadImportSources(keyPath);
            var profile = backend.Import("f16", sources);
            if (profile.Devices.Count != 2 || profile.Devices[0].Axes.Count != 1 || profile.Devices[1].Axes.Count != 1)
                throw new InvalidOperationException("Falcon BMS companion import did not project both controllers and their bound axes.");

            var store = new FileGameWorkspaceStore(Path.Combine(root, "store"));
            var drawings = GameWorkspaceServices.HardwareAsync().GetAwaiter().GetResult();
            var drawingIds = drawings.Select(d => d.DeviceId).ToArray();
            var tqsDrawing = drawings.First(d => d.DeviceId.Contains("viper", StringComparison.OrdinalIgnoreCase)).DeviceId;
            var workspace = new GameWorkspace(1, Guid.NewGuid(), "BMS Smoke Profile", profile, new());
            var session = new GameProfileSession(backend, workspace, policy, drawingIds, () => [tqs, ava], referenceMatcher: backend);
            session.ConnectController(tqs.PhysicalGuid, tqsDrawing, "bms:0");
            store.Save(session.Snapshot, null);

            var services = new GameWorkspaceServices(store, new GameSmokeDiscovery(tqs, ava));
            using var window = new GenericGameWorkspaceWindow(new FalconBmsSimulatorModule(), services, workspace.Id);
            window.Show();
            ThemeControlSmoke.Pump(window);
            try
            {
                if (!window.Title.Contains("Falcon BMS", StringComparison.Ordinal))
                    throw new InvalidOperationException("GenericGameWorkspaceWindow did not display Falcon BMS title.");
                var deviceLists = FindDescendants<ListBox>(window).Where(lb => lb.DisplayMemberPath == "Label").ToArray();
                if (deviceLists.Length == 0 || deviceLists[0].Items.Count != 2)
                    throw new InvalidOperationException("Falcon BMS workspace did not list both imported controllers.");
            }
            finally
            {
                window.Close();
            }

            var textPlan = backend.Export(session.Snapshot.Profile);
            var binaryFiles = backend.ExportBinaryFiles(session.Snapshot.Profile);
            if (!textPlan.Files.ContainsKey("BMS - Auto.key") || !textPlan.Files.ContainsKey("DeviceSorting.txt") ||
                !binaryFiles.TryGetValue("axismapping.dat", out var exportedAxis) || exportedAxis.Length != FalconBmsAxisMapping.ExpectedByteLength)
                throw new InvalidOperationException("Falcon BMS export did not emit .key, DeviceSorting.txt, and 504-byte axismapping.dat.");
        }

        private static IEnumerable<T> FindDescendants<T>(DependencyObject root) where T : DependencyObject
        {
            var count = VisualTreeHelper.GetChildrenCount(root);
            for (var i = 0; i < count; i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T match) yield return match;
                foreach (var nested in FindDescendants<T>(child)) yield return nested;
            }
        }
        #endregion END private helpers
    }
}
