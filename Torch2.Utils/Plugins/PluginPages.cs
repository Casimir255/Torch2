#nullable enable
using Torch2.API.Plugins;
using Torch2.API.Games;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Torch2.PluginsAPI;

namespace Torch2.Utils.Plugins
{
    /// <summary>Turns what a plugin's page says into something the website can draw, and finds the code of its buttons again.</summary>
    internal sealed class PageModelBuilder : PageBuilder
    {
        private const int MaxRows = 1000;

        private readonly Dictionary<string, Func<Dictionary<string, JsonElement>, Task<string?>>> _actions = new();

        public PageModelBuilder(IWebsiteUser user) => User = user;

        public override IWebsiteUser User { get; }

        public PageModel Model { get; } = new();

        public Task<string?> RunAsync(string buttonId, Dictionary<string, JsonElement> values) => _actions.TryGetValue(buttonId, out var action)
            ? action(values)
            : throw new PluginException("The page has changed, and what you chose isn't there any more.");

        public override void Heading(string text) => Add(PageBlockKind.Heading, text);

        public override void Text(string text) => Add(PageBlockKind.Text, text);

        public override void Message(string text, MessageKind kind = MessageKind.Info) => Add(kind switch
        {
            MessageKind.Success => PageBlockKind.Success,
            MessageKind.Warning => PageBlockKind.Warning,
            MessageKind.Error => PageBlockKind.Error,
            _ => PageBlockKind.Info
        }, text);

        public override void Value(string label, object? value) =>
            Continue(PageBlockKind.Values).Rows.Add(new PageRow { Key = label, Cells = { label, Display(value) } });

        public override void Button(string label, Func<Task<string?>> press, string? confirm = null, bool destructive = false) =>
            Continue(PageBlockKind.Buttons).Buttons.Add(AddButton($"button/{label}", label, confirm, destructive, _ => press()));

        public override void Form<T>(string title, T values, Func<T, Task<string?>> submit, string button = "Save")
        {
            var settings = new SettingsClass(typeof(T));
            var block = Add(PageBlockKind.Form, title);
            block.Fields = settings.Fields;
            block.Values = SettingValues.WithoutSecrets(block.Fields, settings.Read(values));
            block.Buttons.Add(AddButton($"form/{title}", button, null, false, sent =>
            {
                if (!SettingValues.TryMerge(block.Fields, block.Values, sent, out var merged, out var error))
                    throw new PluginException(error);
                return submit((T)settings.Create(merged));
            }));
        }

        internal override void AddTable<T>(IEnumerable<T> rows, Func<T, object> key, TableBuilder<T> table, string empty)
        {
            var block = Add(PageBlockKind.Table, empty);
            block.Columns = table.Columns.Select(c => c.Title).ToList();
            var number = Model.Blocks.Count(b => b.Kind == PageBlockKind.Table);
            foreach (var row in rows.Take(MaxRows))
            {
                var id = Display(key(row));
                block.Rows.Add(new PageRow
                {
                    Key = id,
                    Cells = table.Columns.Select(c => Display(c.Value(row))).ToList(),
                    Buttons = table.Buttons.Select(b => AddButton($"table/{number}/{b.Label}/{id}", b.Label, b.Confirm?.Invoke(row), b.Destructive, _ => b.Press(row))).ToList()
                });
            }
        }

        private PageButton AddButton(string id, string label, string? confirm, bool destructive, Func<Dictionary<string, JsonElement>, Task<string?>> press)
        {
            if (_actions.ContainsKey(id))
                throw new PluginException($"The page has two buttons that can't be told apart: {id}");
            _actions.Add(id, press);
            return new PageButton { Id = id, Label = label, Confirm = confirm, Destructive = destructive };
        }

        private PageBlock Add(PageBlockKind kind, string text = "")
        {
            var block = new PageBlock { Kind = kind, Text = text };
            Model.Blocks.Add(block);
            return block;
        }

        private PageBlock Continue(PageBlockKind kind) => Model.Blocks.LastOrDefault() is { } last && last.Kind == kind ? last : Add(kind);

        private static string Display(object? value) => value switch
        {
            null => "",
            bool on => on ? "Yes" : "No",
            DateTime time => time.ToString("g", CultureInfo.CurrentCulture),
            IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? ""
        };
    }
}
