namespace Heimdall.Application.Interfaces
{
    /// <summary>Optional capability allowing a simulator backend to load companion files alongside a primary profile file during import.</summary>
    public interface IGenericCompanionSourceLoader
    {
        #region BEGIN Public
        /// <summary>Reads the primary profile file plus any sibling companion files (such as device-order or launcher config files).</summary>
        /// <param name="primaryFilePath">Absolute path to the user-selected primary profile file.</param>
        /// <returns>Dictionary mapping relative/base filenames to their UTF-8 text contents.</returns>
        IReadOnlyDictionary<string, string> ReadImportSources(string primaryFilePath);
        #endregion END Public
    }
}
