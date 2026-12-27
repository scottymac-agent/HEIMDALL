using Heimdall.Application.Games;
using Heimdall.Application.Interfaces;
using Heimdall.FalconBms;

namespace Heimdall.App.Games
{
    /// <summary>Plugin module mounting Falcon BMS into the generic workspace host.</summary>
    internal sealed class FalconBmsSimulatorModule : IGameSimulatorModule
    {
        #region BEGIN Public
        /// <inheritdoc/>
        public SimulatorDescriptor Descriptor => SimulatorCatalog.FalconBms;
        /// <inheritdoc/>
        public ISimProfileBackend CreateBackend() => new FalconBmsProfileBackend();
        /// <inheritdoc/>
        public string ImportFileFilter => "Falcon BMS key profiles (*.key)|*.key|All files (*.*)|*.*";
        /// <inheritdoc/>
        public string ImportDialogTitle => "Import Falcon BMS .key profile";
        /// <inheritdoc/>
        public string DefaultContextId => "f16";
        #endregion END Public
    }
}
