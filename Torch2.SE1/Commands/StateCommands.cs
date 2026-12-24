using Torch2.SE1.Services;
using Torch2.Utils.Commands;
using Torch2.Utils.Commands.StateCommands;
using Torch2.Utils.Services;
using System;
using System.Diagnostics;
using Torch2.API.Machines;
using Torch2.Utils.Services.WebPanel;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Torch2.API.Models;
using Torch2.API.Models.Commands;

namespace Torch2.SE1.Commands
{
    /// <summary>
    /// Provides server state management command implementations, including starting, stopping, and reporting the status
    /// of the server.
    /// </summary>
    /// <remarks>This class extends <see cref="ServerStateCommands"/> to handle server state transitions in
    /// response to command requests. It relies on <see cref="GameService"/> and <see cref="ServerStateService"/> to
    /// perform operations and report status. Instances of this class are typically used in server command handling
    /// scenarios to control server lifecycle and state reporting.</remarks>
    public class StateCommands : ServerStateCommands
    {

        private GameService gameService;
        private ServerStateService serverStateService;
        private ICommandContext ctx;
        private readonly ManagerLink _link;

        public StateCommands(GameService service, ServerStateService serverState, ManagerLink link, ICommandContext ctx)
        {
            this.gameService = service;
            this.serverStateService = serverState; 
            this.ctx = ctx;
            _link = link;
        }


        public override void Start()
        {
            if (serverStateService.RequestServerStateChange(ServerStateCommand.Start))
            {
                ctx.Respond("Server is now starting!");
            }
            else
            {
                ctx.Respond("Unable to start the server!");
            }
        }

        public override void Status()
        {
            ctx.Respond(serverStateService.ToString());
        }

        public override void Stop(bool kill = false)
        {
            if (kill)
            {
                // The manager doesn't take this for a crash, and there is a moment for the answer to arrive.
                _link.Client?.ReportState(ServerState.Stopping, "Ended from the console");
                Task.Delay(1000).ContinueWith(_ => Process.GetCurrentProcess().Kill());
                ctx.Respond("The server ends now, without saving.");
                return;
            }

            if (serverStateService.RequestServerStateChange(ServerStateCommand.Stop))
            {
                ctx.Respond("Server is now stopping!");
            }
            else
            {
                ctx.Respond("Unable to stop the server!");
            }
        }


    }
}
