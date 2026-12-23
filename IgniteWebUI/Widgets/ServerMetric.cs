using System.ComponentModel.DataAnnotations;

namespace IgniteWebUI.Widgets;

public enum ServerMetric
{
    [Display(Name = "Sim speed")] SimSpeed,
    Players,
    Grids
}
