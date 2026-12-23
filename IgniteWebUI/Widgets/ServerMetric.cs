using System.ComponentModel.DataAnnotations;
using System.Globalization;
using IgniteAPI.DTOs.Instances;

namespace IgniteWebUI.Widgets;

public enum ServerMetric
{
    [Display(Name = "Sim speed")] SimSpeed,
    Players,
    Grids
}

public static class ServerMetricExtensions
{
    public static double Of(this ServerMetric metric, TorchInstanceBase server) => metric switch
    {
        ServerMetric.Players => server.PlayersOnline,
        ServerMetric.Grids => server.TotalGrids,
        _ => server.SimSpeed
    };

    public static string Text(this ServerMetric metric, double value) =>
        value.ToString(metric == ServerMetric.SimSpeed ? "0.00" : "0", CultureInfo.InvariantCulture);
}
