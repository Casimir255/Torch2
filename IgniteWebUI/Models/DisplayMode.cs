namespace IgniteWebUI.Models;

/// <summary>Whether this browser shows the website dark or light. Remembered in a cookie, so everybody has their own.</summary>
public class DisplayMode
{
    public const string Cookie = "Torch2.Mode";

    public bool IsDark { get; set; } = true;

    public static bool PrefersLight(HttpContext http) => http.Request.Cookies[Cookie] == "light";
}
