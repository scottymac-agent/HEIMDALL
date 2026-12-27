using Heimdall.Application.Interfaces;
using Heimdall.Domain.MultiSim;

namespace Heimdall.FalconBms
{
    /// <summary>Native edit applying a Falcon BMS DX button or POV hat rebind/clear to a portable profile.</summary>
    public sealed class FalconBmsNativeEdit : ISimNativeEdit
    {
        private readonly FalconBmsProfileBackend _backend;
        private readonly string _callback;
        private readonly string _slot;
        private readonly string? _canonicalKey;
        private readonly string? _logicalDeviceId;

        /// <summary>Initializes a native edit; null <paramref name="canonicalKey"/> clears the slot.</summary>
        public FalconBmsNativeEdit(
            FalconBmsProfileBackend backend,
            string callback,
            string slot,
            string? canonicalKey = null,
            string? logicalDeviceId = null)
        {
            _backend = backend ?? throw new ArgumentNullException(nameof(backend));
            ArgumentException.ThrowIfNullOrWhiteSpace(callback);
            ArgumentException.ThrowIfNullOrWhiteSpace(slot);
            _callback = callback;
            _slot = slot;
            _canonicalKey = canonicalKey;
            _logicalDeviceId = logicalDeviceId;
        }

        #region BEGIN Public
        /// <inheritdoc/>
        public string BackendId => _backend.SimId;

        /// <inheritdoc/>
        public ProfileDocument Apply(ProfileDocument profile) =>
            _canonicalKey is null
                ? _backend.ClearAction(profile, _callback, _slot, _logicalDeviceId)
                : _backend.RebindAction(profile, _callback, _slot, _canonicalKey, _logicalDeviceId);
        #endregion END Public
    }
}
