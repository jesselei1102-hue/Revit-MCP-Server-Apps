namespace RevitMCPCommandSet.Models.Common
{
    /// <summary>
    /// One local .rfa (or type-catalog) path to load into the active document.
    /// </summary>
    public class LoadFamilyInfo
    {
        /// <summary>
        /// Absolute path to a local .rfa file. Cloud / Load Autodesk Family is not supported.
        /// </summary>
        public string FilePath { get; set; }

        /// <summary>
        /// Optional: load only this type/symbol (and Type Catalog entry) instead of the whole family.
        /// </summary>
        public string SymbolName { get; set; }

        /// <summary>
        /// When the family is already loaded and the file differs, overwrite it and its parameter values.
        /// Default false: leave the project family alone.
        /// </summary>
        public bool OverwriteExisting { get; set; }
    }
}
