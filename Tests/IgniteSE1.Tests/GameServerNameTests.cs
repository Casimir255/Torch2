using IgniteAPI.Models.SE1;
using IgniteSE1.Services;
using System;
using System.IO;
using Xunit;

namespace IgniteSE1.Tests
{
    /// <summary>Without a name in its settings, the game would call every server "Unnamed server".</summary>
    [Collection("Server folder")]
    public class GameServerNameTests : IDisposable
    {
        private readonly SE1ServerFolder _folder = new SE1ServerFolder(AppContext.BaseDirectory);
        private string Settings => Path.Combine(_folder.Root, SE1ServerFolder.SettingsFile);

        public void Dispose()
        {
            File.Delete(Settings);
            File.Delete(Path.Combine(_folder.Root, "Instance.id"));
            if (Directory.Exists(_folder.Config))
                Directory.Delete(_folder.Config, true);
        }

        private ConfigService Load(string name)
        {
            File.WriteAllText(Settings, $"igniteCMDName: {name}\n");
            var configs = new ConfigService();
            configs.LoadConfig();
            return configs;
        }

        [Theory]
        [InlineData(null, "Mine")]
        [InlineData("", "Mine")]
        [InlineData("  ", "Mine")]
        [InlineData("Set in the game", "Set in the game")]
        public void TheGameGetsTheServersName_UnlessItHasOne(string? inGameSettings, string expected)
        {
            Assert.Equal(expected, Load("Mine").GetGameServerName(inGameSettings));
        }

        [Fact]
        public void ARenamedServer_GetsItsNewNameInTheGame()
        {
            var saved = Load("Old").GetGameServerName(null);
            saved = Load("New").GetGameServerName(saved);
            Assert.Equal("New", saved);

            Assert.Equal("Set in the game", Load("Newer").GetGameServerName("Set in the game"));
        }
    }
}
