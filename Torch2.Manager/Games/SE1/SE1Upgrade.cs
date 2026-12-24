using Torch2.API.Games;
using Torch2.API.Models.SE1;

namespace Torch2.Manager.Games.SE1;

/// <summary>
/// Servers used to have named profiles. The one in use becomes the server's settings, and every other one becomes a
/// server of its own, stopped, with a copy of its world.
/// </summary>
internal static class SE1Upgrade
{
    public static DataUpgrade Create(ServerContext server, string worldKey, string portKey)
    {
        var profiles = new ProfileConversion(server.DataDirectory);
        if (profiles.Active is not { } active)
            return new DataUpgrade { Settings = { [worldKey] = SettingValues.ToElement("My World") } };

        ProfileConversion.CopySettings(active, new SE1ServerFolder(server.DataDirectory));
        return new DataUpgrade
        {
            Settings = { [worldKey] = SettingValues.ToElement(active.TargetWorld) },
            Notes = active.Description ?? "",
            NewServers = profiles.Others.Select(profile => new SplitServer
            {
                Key = profile.Name,
                Name = $"{server.Name} - {profile.Name}",
                Notes = profile.Description ?? "",
                Settings =
                {
                    [worldKey] = SettingValues.ToElement(profile.TargetWorld),
                    [portKey] = SettingValues.ToElement((int)profile.InstancePort)
                },
                Prepare = added =>
                {
                    var folder = new SE1ServerFolder(added.DataDirectory);
                    ProfileConversion.CopySettings(profile, folder);
                    profiles.CopyWorld(profile, folder);
                }
            }).ToList(),
            Finish = () =>
            {
                profiles.BackUpSettings();
                profiles.MoveToBackups();
            }
        };
    }
}
