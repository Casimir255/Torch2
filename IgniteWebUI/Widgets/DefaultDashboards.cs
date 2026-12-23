namespace IgniteWebUI.Widgets;

/// <summary>What dashboards show until somebody changes them.</summary>
public static class DefaultDashboards
{
    public const string HomeId = "home";

    public static IReadOnlyList<WidgetPlacement> Home { get; } =
    [
        WidgetPlacement.At("core.totals", 0, 0, 12, 2),
        WidgetPlacement.At("core.servers", 0, 2, 6, 5),
        WidgetPlacement.At("core.log", 6, 2, 6, 5, ("ProblemsOnly", true)) with { Title = "Warnings and errors" },
        WidgetPlacement.At("core.log", 0, 7, 12, 4)
    ];

    /// <summary>For a server's own page. Widgets without a chosen server show that one.</summary>
    public static IReadOnlyList<WidgetPlacement> Server { get; } =
    [
        WidgetPlacement.At("server.metric", 0, 0, 4, 3, ("Metric", ServerMetric.SimSpeed)) with { Title = "Sim speed" },
        WidgetPlacement.At("server.metric", 4, 0, 4, 3, ("Metric", ServerMetric.Players)) with { Title = "Players" },
        WidgetPlacement.At("server.metric", 8, 0, 4, 3, ("Metric", ServerMetric.Grids)) with { Title = "Grids" },
        WidgetPlacement.At("server.info", 0, 3, 4, 4),
        WidgetPlacement.At("core.log", 4, 3, 8, 4)
    ];
}
