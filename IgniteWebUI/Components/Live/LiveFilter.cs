namespace IgniteWebUI.Components.Live;

/// <summary>A button above a <see cref="LiveList{TItem}"/> that narrows down what it shows.</summary>
public sealed record LiveFilter<TItem>(string Label, Func<TItem, bool> Includes);
