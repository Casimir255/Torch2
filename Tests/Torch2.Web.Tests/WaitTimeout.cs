using System.Runtime.CompilerServices;
using Bunit;

namespace Torch2.Web.Tests;

internal static class WaitTimeout
{
    /// <summary>Tests stop waiting as soon as the page is right, so this only matters on a slow computer.</summary>
    [ModuleInitializer]
    internal static void Set() => BunitContext.DefaultWaitTimeout = TimeSpan.FromSeconds(15);
}
