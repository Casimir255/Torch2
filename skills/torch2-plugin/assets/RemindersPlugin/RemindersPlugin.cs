using System;
using System.Threading;
using Torch2.PluginsAPI;

namespace RemindersPlugin
{
    /// <summary>The website makes a form from this, for each server.</summary>
    public sealed class ReminderSettings
    {
        [Setting("Message", Description = "Shown in the chat to everyone. Empty turns the reminders off", Multiline = true)]
        public string Message { get; set; } = "Type !help to see what you can do here.";

        [Setting("Minutes between reminders", Min = 1, Max = 1440)]
        public int Minutes { get; set; } = 30;
    }

    /// <summary>The start of the plugin. The world is there from WorldLoaded until WorldClosing, so that is when the timer runs.</summary>
    public sealed class RemindersPlugin(Reminder reminder, ILog log) : ServerPlugin
    {
        protected override void WorldLoaded()
        {
            reminder.Start();
            log.Info($"The first reminder comes at {reminder.Next:t}");
        }

        protected override void WorldClosing() => reminder.Stop();
    }

    /// <summary>One object that the plugin, its commands and its page share. The server disposes it at the end.</summary>
    [PluginService]
    public sealed class Reminder : IDisposable
    {
        private readonly ISettings<ReminderSettings> _settings;
        private readonly IChat _chat;
        private readonly ILog _log;
        private readonly Timer _timer;
        private volatile bool _running;

        public Reminder(ISettings<ReminderSettings> settings, IChat chat, ILog log)
        {
            _settings = settings;
            _chat = chat;
            _log = log;
            _timer = new Timer(_ => OnTimer());

            // A change on the website counts at once. This can run on any thread.
            settings.Changed += _ =>
            {
                if (_running)
                    Start();
            };
        }

        public DateTime Next { get; private set; }

        public void Start()
        {
            _running = true;
            // Always read Value again, because each change puts a new object there.
            var pause = TimeSpan.FromMinutes(_settings.Value.Minutes);
            Next = DateTime.Now + pause;
            _timer.Change(pause, pause);
        }

        public void Stop()
        {
            _running = false;
            _timer.Change(Timeout.Infinite, Timeout.Infinite);
        }

        /// <summary>Returns false when there is no message to send.</summary>
        public bool Send()
        {
            var message = _settings.Value.Message;
            if (message.Length == 0)
                return false;
            _chat.Send(message);
            return true;
        }

        public void Dispose() => _timer.Dispose();

        // Runs on a thread of its own. An exception that leaves it would end the whole server.
        private void OnTimer()
        {
            try
            {
                Next = DateTime.Now.AddMinutes(_settings.Value.Minutes);
                Send();
            }
            catch (Exception ex)
            {
                _log.Error("The reminder failed", ex);
            }
        }
    }

    /// <summary>!reminder in the game's chat, and reminder in the server's console.</summary>
    [Commands("reminder", "Messages that come back")]
    public sealed class ReminderCommands(Reminder reminder)
    {
        [Command("next", "When the next reminder comes", Rank = PlayerRank.Player)]
        public string Next() => $"The next reminder comes at {reminder.Next:t}.";

        [Command("send", "Sends the reminder now")]
        public string Send() => reminder.Send() ? "Sent." : throw new PluginException("There is no message. Write one in the plugin's settings.");
    }

    /// <summary>A page on the website for each server with the plugin.</summary>
    [Page("Reminders", RefreshSeconds = 30)]
    public sealed class RemindersPage(Reminder reminder, ISettings<ReminderSettings> settings) : ServerPage
    {
        public override void Build(PageBuilder page)
        {
            page.Value("Next reminder", reminder.Next);
            page.Value("Message", settings.Value.Message);
            // The permission is in plugin.json. On the website, roles give it to people for each server.
            if (page.User.Can("send"))
                page.Button("Send now", () => reminder.Send() ? "Sent." : throw new PluginException("There is no message."));
        }
    }
}
