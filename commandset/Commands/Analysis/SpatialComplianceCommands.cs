using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitMCPCommandSet.Services.Analysis;
using RevitMCPSDK.API.Base;
using System;

namespace RevitMCPCommandSet.Commands.Analysis
{
    public class GetSpatialBoundariesCommand : ExternalEventCommandBase
    {
        private GetSpatialBoundariesEventHandler _handler => (GetSpatialBoundariesEventHandler)Handler;
        public override string CommandName => "get_spatial_boundaries";

        public GetSpatialBoundariesCommand(UIApplication uiApp)
            : base(new GetSpatialBoundariesEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            _handler.SetParameters(parameters);
            if (!RaiseAndWaitForCompletion(60000))
                throw new TimeoutException("get_spatial_boundaries timed out");
            return _handler.Result;
        }
    }

    public class BuildSpatialAdjacencyGraphCommand : ExternalEventCommandBase
    {
        private BuildSpatialAdjacencyGraphEventHandler _handler => (BuildSpatialAdjacencyGraphEventHandler)Handler;
        public override string CommandName => "build_spatial_adjacency_graph";

        public BuildSpatialAdjacencyGraphCommand(UIApplication uiApp)
            : base(new BuildSpatialAdjacencyGraphEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            _handler.SetParameters(parameters);
            if (!RaiseAndWaitForCompletion(60000))
                throw new TimeoutException("build_spatial_adjacency_graph timed out");
            return _handler.Result;
        }
    }

    public class MeasureElementClearanceCommand : ExternalEventCommandBase
    {
        private MeasureElementClearanceEventHandler _handler => (MeasureElementClearanceEventHandler)Handler;
        public override string CommandName => "measure_element_clearance";

        public MeasureElementClearanceCommand(UIApplication uiApp)
            : base(new MeasureElementClearanceEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            _handler.SetParameters(parameters);
            if (!RaiseAndWaitForCompletion(120000))
                throw new TimeoutException("measure_element_clearance timed out");
            return _handler.Result;
        }
    }

    public class ShowAnalysisVisualizationCommand : ExternalEventCommandBase
    {
        private ShowAnalysisVisualizationEventHandler _handler => (ShowAnalysisVisualizationEventHandler)Handler;
        public override string CommandName => "show_analysis_visualization";

        public ShowAnalysisVisualizationCommand(UIApplication uiApp)
            : base(new ShowAnalysisVisualizationEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            _handler.SetParameters(parameters);
            if (!RaiseAndWaitForCompletion(60000))
                throw new TimeoutException("show_analysis_visualization timed out");
            return _handler.Result;
        }
    }

    public class ClearAnalysisVisualizationCommand : ExternalEventCommandBase
    {
        private ClearAnalysisVisualizationEventHandler _handler => (ClearAnalysisVisualizationEventHandler)Handler;
        public override string CommandName => "clear_analysis_visualization";

        public ClearAnalysisVisualizationCommand(UIApplication uiApp)
            : base(new ClearAnalysisVisualizationEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            _handler.SetParameters(parameters);
            if (!RaiseAndWaitForCompletion(30000))
                throw new TimeoutException("clear_analysis_visualization timed out");
            return _handler.Result;
        }
    }
}
