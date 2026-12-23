using IgniteSE1.Services;
using InstanceUtils.Services;
using InstanceUtils.Services.Commands.Contexts;
using InstanceUtils.Services.WebPanel;
using Sandbox.Engine.Networking;
using Sandbox.Game.World;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using IgniteAPI.Attributes;
using IgniteAPI.Machines;
using IgniteAPI.Models.Commands;
using IgniteAPI.Models.Configs;
using IgniteAPI.Models.Schema;
using VRage;
using VRage.Utils;

namespace IgniteSE1.Commands.Configs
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
            if(_ServerStateService.CurrentServerStatus < IgniteAPI.Models.ServerStatusEnum.Idle)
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

        [Command("setmodlist", "Links a mod list to a world")]
        public async Task SetModList(
            [Input("worldname", "Name of the world")] string worldname,
            [Input("modlistname", "Name of the mod list to link")] string modlistname)
        {
            var world = _worlds.GetAllWorlds()
                .Find(w => string.Equals(w.Name, worldname, StringComparison.OrdinalIgnoreCase));

            if (world == null || string.IsNullOrEmpty(world.SessionDirectoryPath))
            {
                ctx.Fail($"World '{worldname}' not found or has no directory path.");
                return;
            }

            try
            {
                var metadata = new WorldModListMetadata
                {
                    ModListName = modlistname,
                    LastUpdated = DateTime.UtcNow
                };

                File.WriteAllText(
                    Path.Combine(world.SessionDirectoryPath, ".modlist"),
                    JsonSerializer.Serialize(metadata, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex)
            {
                ctx.Fail($"Failed to save mod list link: {ex.Message}");
                return;
            }

            if (ctx is WebPanelContext)
            {
                _worlds.LoadAllWorlds();
                _link.Send(ServerEvents.Worlds, _worlds.GetAllWorlds());
                return;
            }

            ctx.RespondLine($"World '{worldname}' linked to mod list '{modlistname}'.");
        }
    }
}
