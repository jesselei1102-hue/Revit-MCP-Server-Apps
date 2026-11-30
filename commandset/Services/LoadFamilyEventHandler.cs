using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitMCPCommandSet.Models.Common;
using RevitMCPCommandSet.Utils;
using RevitMCPSDK.API.Interfaces;

namespace RevitMCPCommandSet.Services
{
    public class LoadFamilyEventHandler : IExternalEventHandler, IWaitableExternalEventHandler
    {
        private UIApplication _uiApp;
        private Document _doc => _uiApp.ActiveUIDocument.Document;

        private readonly ManualResetEvent _resetEvent = new ManualResetEvent(false);

        public List<LoadFamilyInfo> Requests { get; private set; }

        public AIResult<List<LoadFamilyResultInfo>> Result { get; private set; }

        public void SetParameters(List<LoadFamilyInfo> data)
        {
            Requests = data;
            _resetEvent.Reset();
        }

        public void Execute(UIApplication uiapp)
        {
            _uiApp = uiapp;

            try
            {
                var loaded = new List<LoadFamilyResultInfo>();
                var warnings = new List<string>();

                foreach (var request in Requests)
                {
                    try
                    {
                        loaded.Add(LoadOne(request, warnings));
                    }
                    catch (Exception ex)
                    {
                        warnings.Add($"{request?.FilePath ?? "(missing path)"}: {ex.Message}");
                        loaded.Add(new LoadFamilyResultInfo
                        {
                            FilePath = request?.FilePath,
                            Success = false,
                            Message = ex.Message
                        });
                    }
                }

                int ok = loaded.Count(r => r.Success);
                string message = ok == loaded.Count
                    ? $"Loaded {ok} family file(s)."
                    : $"Loaded {ok} of {loaded.Count} family file(s).";

                if (warnings.Count > 0)
                {
                    message += "\n\nWarnings:\n  • " + string.Join("\n  • ", warnings);
                }

                Result = new AIResult<List<LoadFamilyResultInfo>>
                {
                    Success = ok > 0,
                    Message = message,
                    Response = loaded
                };
            }
            catch (Exception ex)
            {
                Result = new AIResult<List<LoadFamilyResultInfo>>
                {
                    Success = false,
                    Message = $"Error loading families: {ex.Message}"
                };
            }
            finally
            {
                _resetEvent.Set();
            }
        }

        private LoadFamilyResultInfo LoadOne(LoadFamilyInfo request, List<string> warnings)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.FilePath))
                throw new ArgumentException("filePath is required.");

            string path = request.FilePath.Trim().Trim('"');
            if (!Path.IsPathRooted(path))
                throw new ArgumentException($"filePath must be an absolute local path: {path}");

            if (!File.Exists(path))
                throw new FileNotFoundException($"Family file not found: {path}");

            string ext = Path.GetExtension(path);
            if (!ext.Equals(".rfa", StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException($"Only local .rfa files are supported (got '{ext}'). Load Autodesk Family / cloud content is not available via API.");

            var options = new FamilyLoadOptions(request.OverwriteExisting);
            bool loadOk;
            Family family = null;
            FamilySymbol loadedSymbol = null;
            bool symbolOnly = !string.IsNullOrWhiteSpace(request.SymbolName);

            // LoadFamily / LoadFamilySymbol manage their own transaction — do not wrap.
            if (symbolOnly)
            {
                loadOk = _doc.LoadFamilySymbol(path, request.SymbolName.Trim(), options, out loadedSymbol);
                if (loadOk && loadedSymbol != null)
                    family = loadedSymbol.Family;
            }
            else
            {
                loadOk = _doc.LoadFamily(path, options, out family);
            }

            if (!loadOk || family == null)
            {
                // Unchanged already-loaded family often still returns true; false usually means refused overwrite or bad file.
                string hint = request.OverwriteExisting
                    ? "Load returned false (file may be invalid or incompatible)."
                    : "Load returned false. If the family is already loaded and differs, set overwriteExisting=true.";
                warnings.Add($"{path}: {hint}");
                return new LoadFamilyResultInfo
                {
                    FilePath = path,
                    Success = false,
                    Message = hint,
                    SymbolName = request.SymbolName
                };
            }

            var symbols = new List<FamilyTypeInfo>();
            using (Transaction tx = new Transaction(_doc, "Activate loaded family types"))
            {
                tx.Start();
                foreach (ElementId symbolId in family.GetFamilySymbolIds())
                {
                    if (_doc.GetElement(symbolId) is FamilySymbol symbol)
                    {
                        if (!symbol.IsActive)
                            symbol.Activate();

                        symbols.Add(new FamilyTypeInfo
                        {
                            FamilyTypeId = symbol.Id.GetValue(),
                            UniqueId = symbol.UniqueId,
                            FamilyName = family.Name,
                            TypeName = symbol.Name,
                            Category = symbol.Category?.Name
                        });
                    }
                }
                tx.Commit();
            }

            string categoryName = family.FamilyCategory?.Name
                ?? loadedSymbol?.Category?.Name
                ?? symbols.FirstOrDefault()?.Category;

            return new LoadFamilyResultInfo
            {
                FilePath = path,
                Success = true,
                Message = symbolOnly
                    ? $"Loaded symbol '{request.SymbolName}' from '{family.Name}'."
                    : $"Loaded family '{family.Name}' with {symbols.Count} type(s).",
                FamilyId = family.Id.GetValue(),
                FamilyName = family.Name,
                Category = categoryName,
                SymbolName = request.SymbolName,
                SymbolId = loadedSymbol?.Id.GetValue(),
                Types = symbols,
                OverwriteExisting = request.OverwriteExisting
            };
        }

        public bool WaitForCompletion(int timeoutMilliseconds = 60000)
        {
            return _resetEvent.WaitOne(timeoutMilliseconds);
        }

        public string GetName() => "Load Family";
    }

    /// <summary>
    /// Quiet overwrite policy for Document.LoadFamily — never shows UI prompts.
    /// </summary>
    internal sealed class FamilyLoadOptions : IFamilyLoadOptions
    {
        private readonly bool _overwrite;

        public FamilyLoadOptions(bool overwrite)
        {
            _overwrite = overwrite;
        }

        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
        {
            overwriteParameterValues = _overwrite;
            return _overwrite;
        }

        public bool OnSharedFamilyFound(
            Family sharedFamily,
            bool familyInUse,
            out FamilySource source,
            out bool overwriteParameterValues)
        {
            source = FamilySource.Family;
            overwriteParameterValues = _overwrite;
            return _overwrite;
        }
    }

    public class LoadFamilyResultInfo
    {
        public string FilePath { get; set; }
        public bool Success { get; set; }
        public string Message { get; set; }
        public long? FamilyId { get; set; }
        public string FamilyName { get; set; }
        public string Category { get; set; }
        public string SymbolName { get; set; }
        public long? SymbolId { get; set; }
        public List<FamilyTypeInfo> Types { get; set; }
        public bool OverwriteExisting { get; set; }
    }
}
