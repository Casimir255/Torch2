using IgniteAPI.Models.SE1;
using IgniteSE1.Services;
using System;
using System.IO;
using System.Linq;
using Xunit;

namespace IgniteSE1.Tests
{
    /// <summary>A server that was started by hand converts its own profiles, because no manager does it.</summary>
    [Collection("Server folder")]
    public class ProfileConversionTests : IDisposable
    {
        private readonly SE1ServerFolder _folder = new SE1ServerFolder(AppContext.BaseDirectory);
        private string Profiles => Path.Combine(_folder.Root, "Profiles");
        private string Settings => Path.Combine(_folder.Root, SE1ServerFolder.SettingsFile);

        private string Folder(string name) => Path.Combine(_folder.Root, name);

        public void Dispose()
        {
            File.Delete(Settings);
            File.Delete(Path.Combine(_folder.Root, "Instance.id"));
            foreach (var folder in new[] { Profiles, _folder.Config, _folder.Backups, _folder.Worlds, Folder("Game"), Folder("Mods"), Folder("SteamCMD") }.Where(Directory.Exists))
                Directory.Delete(folder, true);
        }

        [Fact]
        public void LoadConfig_TurnsTheActiveProfileIntoTheServersSettings()
        {
            File.WriteAllText(Settings, "targetInstance: Main\nigniteCMDName: Mine\n");
            foreach (var name in new[] { "Main", "Other" })
            {
                Directory.CreateDirectory(Path.Combine(Profiles, name));
                File.WriteAllText(Path.Combine(Profiles, name, "instancecfg.yaml"), $"targetWorld: World {name}\n");
                File.WriteAllText(Path.Combine(Profiles, name, SE1ServerFolder.DedicatedFile), name);
            }

            new ConfigService().LoadConfig();
            var configs = new ConfigService();
            configs.LoadConfig();

            Assert.Equal("World Main", configs.ActiveWorld);
            Assert.Equal("Mine", configs.Config.IgniteCMDName);
            Assert.Equal("Main", File.ReadAllText(_folder.DedicatedConfig));
            Assert.False(Directory.Exists(Profiles));
            Assert.Equal(2, Directory.GetDirectories(Assert.Single(Directory.GetDirectories(_folder.Backups))).Length);
        }
    }
}
