using System.Linq;
using Torch2.PluginsAPI;

namespace WelcomePlugin
{
    /// <summary>Shown on the website for each server that uses the plugin.</summary>
    [Page("Visits", RefreshSeconds = 10)]
    public sealed class VisitsPage(Visits visits, IPlayers players, IChat chat) : ServerPage
    {
        public override void Build(PageBuilder page)
        {
            page.Value("Players online", players.Online.Count);
            page.Value("Players who were ever here", visits.All.Count);

            page.Heading("Players");
            page.Table(visits.All, v => v.SteamId, table =>
            {
                table.Column("Name", v => v.Name).Column("Visits", v => v.Count);

                // The permissions are in plugin.json. Roles on the website give them to people.
                if (page.User.Can("forget"))
                {
                    table.Button("Forget", v =>
                    {
                        visits.Forget(v.SteamId);
                        return $"Forgot {v.Name}.";
                    }, v => $"Forget how often {v.Name} was here?", destructive: true);
                }
            }, empty: "Nobody was here yet.");

            if (!page.User.Can("message"))
                return;

            page.Form("Message to everyone", new Message(), message =>
            {
                chat.Send(message.Text);
                return "Sent.";
            }, "Send");
        }

        public sealed class Message
        {
            [Setting("Message", Required = true)]
            public string Text { get; set; } = "";
        }
    }
}
