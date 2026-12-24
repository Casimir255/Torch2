using Torch2.SE1.Services;
using Torch2.Utils.Services;
using Torch2.Utils.Services.Commands.Contexts;
using Torch2.Utils.Services.WebPanel;
using Sandbox.Engine.Networking;
using Sandbox.Game.World;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Torch2.API.Attributes;
using Torch2.API.Machines;
using Torch2.API.Models.Commands;
using Torch2.API.Models.Configs;
using VRage;
using VRage.Utils;

namespace Torch2.SE1.Commands.Configs
{

    [CommandGroup("config/worlds", "Commands to manage the server's worlds", CommandTypeEnum.AdminOnly)]
    public class WorldCommands
    {
        //Prob need to rework the commands here
        
        private ICommandContext ctx;
        private WorldManager _worlds;
        private ConfigService _configs;
        private ManagerLink _link;
        private ServerStateService _ServerStateService;


        public WorldCommands(ICommandContext ctxICommandContext, WorldManager worlds, ConfigService configs, ManagerLink link, ServerStateService serverstate)
        {
            this.ctx = ctxICommandContext;
            _worlds = worlds;
            _configs = configs;
            _link = link;
            _ServerStateService = serverstate;
        }


        [Command("list", "Displays all the worlds")]
        public async Task List()
        {
            _worlds.LoadAllWorlds();
            var instances = _worlds.GetAllWorlds();

            if (ctx is WebPanelContext)
            {
                _link.Send(ServerEvents.Worlds, instances);
                return;
            }

            ctx.RespondLine("All Worlds:");
            foreach (var instance in instances)
            {
                ctx.RespondLine($"{instance.Name} - Created On {instance.CreatedUtc.ToShortDateString()}");
            }
        }

        [Command("custom", "Displays all custom worlds")]
        public async Task GetCustomWorlds()
        {
            if(_ServerStateService.CurrentServerStatus < Torch2.API.Models.ServerStatusEnum.Idle)
            {
                ctx.Fail("The server is still loading. Try again in a moment.");
                return;
            }

            //Retrieves all viable world infos
            List<MyWorldInfo> allWorlds = MyLocalCache.GetAllWorldInfos();

            if (ctx is WebPanelContext)
            {
                //Actual world properties
                List<WorldInfo> worldInfos = new List<WorldInfo>();
                foreach(var world in allWorlds)
                {
                    //Keeen why

                    WorldInfo panelworld = new WorldInfo();
                    panelworld.Name = WorldManager.TemplateName(world);
                    panelworld.Description = MyTexts.GetString(world.DescriptionId);
                    panelworld.ScenarioName = world.ScenarioName;
                    panelworld.Briefing = world.Briefing;
                    panelworld.IsCorrupted = world.IsCorrupted;
                    panelworld.HasPlanets = world.HasPlanets;
                    panelworld.IsCampaign = world.IsCampaign;
                    panelworld.SessionDirectoryPath = world.SessionDirectoryPath;

                    worldInfos.Add(panelworld);
                }


                _link.Send(ServerEvents.WorldTemplates, worldInfos);
                return;
            }

            ctx.RespondLine("All Worlds:");
            foreach (var world in allWorlds)
            {
                ctx.RespondLine(WorldManager.TemplateName(world));
            }

        }




        [Command("create", "Creates a new world. Optionally uses specific premade name")]
        public async Task NewWorld(
            [Input("worldname", "User specified world name")] string worldname,
            [Option("template", "Template world to use as base")] string template = "")
        {
            if (string.IsNullOrEmpty(worldname))
            {
                ctx.Fail("A worldname is required");
                return;
            }

            if (!_worlds.TryCreateWorld(worldname, template, out string reason))
            {
                ctx.Fail($"Failed to create a new world: {reason}");
                return;
            }
            else
            {
                ctx.RespondLine($"Successfully created new world {worldname}");
            }
        }


        [Command("use", "Sets the world that loads when the server starts")]
        public async Task UseWorld([Input("worldname", "Name of the world")] string worldname)
        {
            if (ManagedEnvironment.IsManaged)
            {
                ctx.Fail("Choose the world on the website. The manager decides which one this server starts with.");
                return;
            }

            var world = _configs.Folder.GetWorldNames().Find(w => string.Equals(w, worldname, StringComparison.OrdinalIgnoreCase));
            if (world == null)
            {
                ctx.Fail($"World '{worldname}' does not exist.");
                return;
            }

            _configs.Config.ActiveWorld = world;
            _configs.Config.Save();
            ctx.RespondLine($"The server starts with '{world}' from now on.");
        }

        [Command("delete", "Deletes the specified world")]
        public async Task DeleteWorld([Input("worldname", "Name of the world to delete")] string worldname)
        {
            if (string.IsNullOrWhiteSpace(worldname))
            {
                ctx.Fail("A world name is required.");
                return;
            }

            if (!_worlds.TryDeleteWorld(worldname, out string reason))
            {
                ctx.Fail(reason);
                return;
            }

            ctx.RespondLine($"Successfully deleted world '{worldname}'.");
        }
    }
}
