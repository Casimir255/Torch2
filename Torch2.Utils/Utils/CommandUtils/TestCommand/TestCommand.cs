using Torch2.SE1.Services;
using Torch2.Utils.Commands;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Torch2.API.Attributes;
using Torch2.API.Models.Commands;

namespace Torch2.Utils.Commands.TestCommand
{
    [CommandGroup("utils", "Simple CLI utilities", CommandTypeEnum.AdminOnly)]
    public class TestCommand
    {
        private GameService gameService;
        private ICommandContext ctx;

        public TestCommand(GameService service, ICommandContext ctx) 
        {
            this.gameService = service;
            this.ctx = ctx;
        }


        [Command("ping", "Pings the server")]
        public void Start()
        {
            ctx.Respond("Pong");
        }


        [Command("basedir", "Shows the folder that Torch2 runs from")]
        public void Stop()
        {
            ctx.Respond(AppDomain.CurrentDomain.BaseDirectory);
        }


        /*
        [GroupCommandActionAttribute]
        public void Execute(ICommandContext ctx)
        {
            ctx.Respond("Pong");
        }
        */

        
    }
}
