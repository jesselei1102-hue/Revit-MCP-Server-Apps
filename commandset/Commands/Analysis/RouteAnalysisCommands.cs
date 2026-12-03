using Autodesk.Revit.UI;
using Newtonsoft.Json.Linq;
using RevitMCPCommandSet.Services.Analysis;
using RevitMCPSDK.API.Base;
using System;

namespace RevitMCPCommandSet.Commands.Analysis
{
    public class GetRouteAnalysisSettingsCommand : ExternalEventCommandBase
    {
        private GetRouteAnalysisSettingsEventHandler _handler => (GetRouteAnalysisSettingsEventHandler)Handler;
        public override string CommandName => "get_route_analysis_settings";

        public GetRouteAnalysisSettingsCommand(UIApplication uiApp)
            : base(new GetRouteAnalysisSettingsEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            _handler.SetParameters(parameters);
            if (!RaiseAndWaitForCompletion(30000))
                throw new TimeoutException("get_route_analysis_settings timed out");
            return _handler.Result;
        }
    }

    public class SetRouteAnalysisSettingsCommand : ExternalEventCommandBase
    {
        private SetRouteAnalysisSettingsEventHandler _handler => (SetRouteAnalysisSettingsEventHandler)Handler;
        public override string CommandName => "set_route_analysis_settings";

        public SetRouteAnalysisSettingsCommand(UIApplication uiApp)
            : base(new SetRouteAnalysisSettingsEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            _handler.SetParameters(parameters);
            if (!RaiseAndWaitForCompletion(30000))
                throw new TimeoutException("set_route_analysis_settings timed out");
            return _handler.Result;
        }
    }

    public class GetPathsOfTravelCommand : ExternalEventCommandBase
    {
        private GetPathsOfTravelEventHandler _handler => (GetPathsOfTravelEventHandler)Handler;
        public override string CommandName => "get_paths_of_travel";

        public GetPathsOfTravelCommand(UIApplication uiApp)
            : base(new GetPathsOfTravelEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            _handler.SetParameters(parameters);
            if (!RaiseAndWaitForCompletion(30000))
                throw new TimeoutException("get_paths_of_travel timed out");
            return _handler.Result;
        }
    }

    public class CreatePathOfTravelCommand : ExternalEventCommandBase
    {
        private CreatePathOfTravelEventHandler _handler => (CreatePathOfTravelEventHandler)Handler;
        public override string CommandName => "create_path_of_travel";

        public CreatePathOfTravelCommand(UIApplication uiApp)
            : base(new CreatePathOfTravelEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            _handler.SetParameters(parameters);
            if (!RaiseAndWaitForCompletion(120000))
                throw new TimeoutException("create_path_of_travel timed out");
            return _handler.Result;
        }
    }

    public class FindShortestPathsCommand : ExternalEventCommandBase
    {
        private FindShortestPathsEventHandler _handler => (FindShortestPathsEventHandler)Handler;
        public override string CommandName => "find_shortest_paths";

        public FindShortestPathsCommand(UIApplication uiApp)
            : base(new FindShortestPathsEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            _handler.SetParameters(parameters);
            if (!RaiseAndWaitForCompletion(120000))
                throw new TimeoutException("find_shortest_paths timed out");
            return _handler.Result;
        }
    }

    public class UpdatePathsOfTravelCommand : ExternalEventCommandBase
    {
        private UpdatePathsOfTravelEventHandler _handler => (UpdatePathsOfTravelEventHandler)Handler;
        public override string CommandName => "update_paths_of_travel";

        public UpdatePathsOfTravelCommand(UIApplication uiApp)
            : base(new UpdatePathsOfTravelEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            _handler.SetParameters(parameters);
            if (!RaiseAndWaitForCompletion(120000))
                throw new TimeoutException("update_paths_of_travel timed out");
            return _handler.Result;
        }
    }

    public class ModifyPathOfTravelWaypointsCommand : ExternalEventCommandBase
    {
        private ModifyPathOfTravelWaypointsEventHandler _handler => (ModifyPathOfTravelWaypointsEventHandler)Handler;
        public override string CommandName => "modify_path_of_travel_waypoints";

        public ModifyPathOfTravelWaypointsCommand(UIApplication uiApp)
            : base(new ModifyPathOfTravelWaypointsEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            _handler.SetParameters(parameters);
            if (!RaiseAndWaitForCompletion(60000))
                throw new TimeoutException("modify_path_of_travel_waypoints timed out");
            return _handler.Result;
        }
    }

    public class SetRevealObstaclesModeCommand : ExternalEventCommandBase
    {
        private SetRevealObstaclesModeEventHandler _handler => (SetRevealObstaclesModeEventHandler)Handler;
        public override string CommandName => "set_reveal_obstacles_mode";

        public SetRevealObstaclesModeCommand(UIApplication uiApp)
            : base(new SetRevealObstaclesModeEventHandler(), uiApp)
        {
        }

        public override object Execute(JObject parameters, string requestId)
        {
            _handler.SetParameters(parameters);
            if (!RaiseAndWaitForCompletion(30000))
                throw new TimeoutException("set_reveal_obstacles_mode timed out");
            return _handler.Result;
        }
    }
}
