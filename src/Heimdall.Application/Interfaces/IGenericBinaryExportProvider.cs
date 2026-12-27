using Heimdall.Domain.MultiSim;

namespace Heimdall.Application.Interfaces
{
    /// <summary>Optional capability allowing a simulator backend to emit binary native files alongside text export files.</summary>
    public interface IGenericBinaryExportProvider
    {
        #region BEGIN Public
        /// <summary>Returns binary files (filename to raw bytes) to write during native profile export.</summary>
        /// <param name="profile">Portable profile document containing preserved native evidence.</param>
        IReadOnlyDictionary<string, byte[]> ExportBinaryFiles(ProfileDocument profile);
        #endregion END Public
    }
}
