using Torch2.SE1.Configs;
using Xunit;

namespace Torch2.SE1.Tests
{
    public class SE1ConfigTests
    {
        private readonly ITestOutputHelper _output;

        public SE1ConfigTests(ITestOutputHelper output)
        {
            _output = output;
        }

        /// <summary>
        /// Verifies that a default-constructed SE1Config has the expected values
        /// for WindowName, AutoStartServer, and ActiveWorld.
        /// </summary>
        [Fact]
        public void DefaultValues_AreCorrect()
        {
            var cfg = new SE1Config();

            _output.WriteLine($"WindowName: {cfg.WindowName}");
            _output.WriteLine($"AutoStartServer: {cfg.AutoStartServer}");
            _output.WriteLine($"ActiveWorld: {cfg.ActiveWorld}");

            Assert.Equal("Torch2 SE1", cfg.WindowName);
            Assert.True(cfg.AutoStartServer);
            Assert.Equal("", cfg.ActiveWorld);
        }

        /// <summary>Verifies that the name from when Torch2 was called Ignite is taken over, and saved with its new name.</summary>
        [Theory]
        [InlineData("Mine", "Mine")]
        [InlineData("Ignite SE1", "Torch2 SE1")]
        public void OldWindowName_IsTakenOver(string old, string expected)
        {
            var file = System.IO.Path.GetTempFileName();
            try
            {
                System.IO.File.WriteAllText(file, $"igniteCMDName: {old}\nautoStartServer: false\n");
                var cfg = SE1Config.LoadYaml(file);
                Assert.Equal(expected, cfg.WindowName);
                Assert.False(cfg.AutoStartServer);

                cfg.Save();
                var saved = System.IO.File.ReadAllText(file);
                Assert.Contains($"windowName: {expected}", saved);
                Assert.DoesNotContain("igniteCMDName", saved);
            }
            finally
            {
                System.IO.File.Delete(file);
            }
        }

        /// <summary>
        /// Verifies that the nested DirectoriesConfig has correct default paths for
        /// SteamCMD, Game, Mods, and Worlds directories.
        /// </summary>
        [Fact]
        public void DirectoriesConfig_HasDefaults()
        {
            var cfg = new SE1Config();

            _output.WriteLine($"SteamCMDFolder: {cfg.Directories.SteamCMDFolder}");
            _output.WriteLine($"Game: {cfg.Directories.Game}");
            _output.WriteLine($"ModStorage: {cfg.Directories.ModStorage}");
            _output.WriteLine($"WorldsDir: {cfg.Directories.WorldsDir}");

            Assert.NotNull(cfg.Directories);
            Assert.Equal("SteamCMD", cfg.Directories.SteamCMDFolder);
            Assert.Equal("Game", cfg.Directories.Game);
            Assert.Equal("Mods", cfg.Directories.ModStorage);
            Assert.Equal("Worlds", cfg.Directories.WorldsDir);
        }
    }
}
