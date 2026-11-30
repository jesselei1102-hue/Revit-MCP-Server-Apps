using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitMCPSDK.API.Base;
using RevitMCPCommandSet.Models.Common;
using RevitMCPCommandSet.Services;

namespace RevitMCPCommandSet.Commands
{
    public class LoadFamilyCommand : ExternalEventCommandBase
    {
        private LoadFamilyEventHandler _handler => (LoadFamilyEventHandler)Handler;

        public override string CommandName => "load_family";

        public LoadFamilyCommand(UIApplication uiApp)
            : base(new LoadFamilyEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            try
            {
                List<LoadFamilyInfo> data = parameters["data"]?.ToObject<List<LoadFamilyInfo>>();
                if (data == null || data.Count == 0)
                    throw new ArgumentNullException(nameof(data), "No family file data provided");

                _handler.SetParameters(data);

                // Large .rfa files can take a while; keep headroom above the default 10s.
                if (RaiseAndWaitForCompletion(120000))
                {
                    return _handler.Result;
                }

                throw new TimeoutException("Load family operation timed out");
            }
            catch (Exception ex)
            {
                throw new Exception($"Failed to load family: {ex.Message}");
            }
        }
    }
}
