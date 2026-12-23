using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Torch2.PluginsAPI
{
    /// <summary>
    /// A page on the website for each server that runs the plugin. The plugin says what is on it, and the website draws
    /// it, so it needs no code on the website. A new object is made each time, with a constructor like
    /// <see cref="ServerPlugin"/>.
    /// </summary>
    public abstract class ServerPage
    {
        /// <summary>
        /// Says what is on the page. It also runs when someone presses a button, to find that button's code, so it
        /// shouldn't change anything itself. Runs on the game's thread.
        /// </summary>
        public abstract void Build(PageBuilder page);
    }

    /// <summary>Gives a <see cref="ServerPage"/> its title. Every page needs it.</summary>
    [AttributeUsage(AttributeTargets.Class, Inherited = false)]
    public sealed class PageAttribute : Attribute
    {
        public PageAttribute(string title) => Title = title;

        public string Title { get; }

        /// <summary>Where the page comes when a plugin has more than one. Lower is first.</summary>
        public int Order { get; set; }

        /// <summary>Draws the page again every so many seconds while someone looks at it. 0 never does.</summary>
        public int RefreshSeconds { get; set; }

        /// <summary>
        /// The id of the permission in plugin.json that somebody needs to open the page. Without it, they need "Use
        /// plugin pages".
        /// </summary>
        public string Permission { get; set; } = "";
    }

    /// <summary>Somebody who uses the website.</summary>
    public interface IWebsiteUser
    {
        string Name { get; }

        /// <summary>Whether their roles allow one of the permissions in plugin.json on this server. Administrators have all of them.</summary>
        /// <param name="permission">The id of the permission, such as "reset".</param>
        bool Can(string permission);
    }

    public enum MessageKind
    {
        Info,
        Success,
        Warning,
        Error
    }

    /// <summary>
    /// What a page consists of, from top to bottom. The code of a button gets no arguments, and can return text to show
    /// when it is done. Throw a <see cref="PluginException"/> to say why something can't be done.
    /// </summary>
    public abstract class PageBuilder
    {
        /// <summary>
        /// Who looks at the page. Only add a button when they may use it. That is enough, because nobody can press a
        /// button that isn't on their page.
        /// </summary>
        public abstract IWebsiteUser User { get; }

        public abstract void Heading(string text);
        public abstract void Text(string text);
        public abstract void Message(string text, MessageKind kind = MessageKind.Info);

        /// <summary>A name with a value next to it. Values that follow each other are shown together.</summary>
        public abstract void Value(string label, object? value);

        /// <param name="label">What it does. Two buttons on a page need different labels.</param>
        /// <param name="press">What happens.</param>
        /// <param name="confirm">A question to ask first.</param>
        /// <param name="destructive">True when it can't be undone. The button is then red.</param>
        public abstract void Button(string label, Func<Task<string?>> press, string? confirm = null, bool destructive = false);

        public void Button(string label, Func<string?> press, string? confirm = null, bool destructive = false) =>
            Button(label, () => Task.FromResult(press()), confirm, destructive);

        /// <param name="rows">The rows, at most 1000.</param>
        /// <param name="key">What tells the rows apart, such as an id. The button of a row uses it to find the row again.</param>
        /// <param name="describe">Adds the columns and buttons.</param>
        /// <param name="empty">Shown when there are no rows.</param>
        public void Table<T>(IEnumerable<T> rows, Func<T, object> key, Action<TableBuilder<T>> describe, string empty = "Nothing here yet.")
        {
            var table = new TableBuilder<T>();
            describe(table);
            AddTable(rows, key, table, empty);
        }

        /// <summary>A form with the <see cref="SettingAttribute"/> properties of a class.</summary>
        /// <param name="title">What it is for. Two forms on a page need different titles.</param>
        /// <param name="values">What is filled in at first.</param>
        /// <param name="submit">Gets what was filled in.</param>
        /// <param name="button">The text on its button.</param>
        public abstract void Form<T>(string title, T values, Func<T, Task<string?>> submit, string button = "Save") where T : class, new();

        public void Form<T>(string title, T values, Func<T, string?> submit, string button = "Save") where T : class, new() =>
            Form(title, values, v => Task.FromResult(submit(v)), button);

        internal abstract void AddTable<T>(IEnumerable<T> rows, Func<T, object> key, TableBuilder<T> table, string empty);
    }

    public sealed class TableBuilder<T>
    {
        internal TableBuilder() { }

        internal List<(string Title, Func<T, object?> Value)> Columns { get; } = new();
        internal List<(string Label, Func<T, Task<string?>> Press, Func<T, string>? Confirm, bool Destructive)> Buttons { get; } = new();

        public TableBuilder<T> Column(string title, Func<T, object?> value)
        {
            Columns.Add((title, value));
            return this;
        }

        /// <summary>A button in every row.</summary>
        public TableBuilder<T> Button(string label, Func<T, Task<string?>> press, Func<T, string>? confirm = null, bool destructive = false)
        {
            Buttons.Add((label, press, confirm, destructive));
            return this;
        }

        /// <summary>A button in every row.</summary>
        public TableBuilder<T> Button(string label, Func<T, string?> press, Func<T, string>? confirm = null, bool destructive = false) =>
            Button(label, row => Task.FromResult(press(row)), confirm, destructive);
    }
}
