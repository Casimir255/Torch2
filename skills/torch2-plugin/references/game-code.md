# Using the game's code

`Torch2.PluginsAPI` has no types for grids, blocks, factions or items. For those, use the game's own classes, as the game's mods and the old Torch plugins did. They have no promise to stay the same: a game update can break them.

## References

The DLLs are in `DedicatedServer64` of a Space Engineers dedicated server. A manager keeps it in `Data\Games\se1\public\DedicatedServer64` in its folder, unless its data is elsewhere. Add this list, because the types in one DLL use those in the others. Never copy them:

```xml
<PropertyGroup>
  <PlatformTarget>x64</PlatformTarget>
  <GameFolder>C:\Torch2\Manager\Data\Games\se1\public\DedicatedServer64</GameFolder>
</PropertyGroup>
<ItemGroup>
  <Reference Include="Sandbox.Common" HintPath="$(GameFolder)\Sandbox.Common.dll" Private="false" />
  <Reference Include="Sandbox.Game" HintPath="$(GameFolder)\Sandbox.Game.dll" Private="false" />
  <Reference Include="SpaceEngineers.Game" HintPath="$(GameFolder)\SpaceEngineers.Game.dll" Private="false" />
  <Reference Include="VRage" HintPath="$(GameFolder)\VRage.dll" Private="false" />
  <Reference Include="VRage.Game" HintPath="$(GameFolder)\VRage.Game.dll" Private="false" />
  <Reference Include="VRage.Library" HintPath="$(GameFolder)\VRage.Library.dll" Private="false" />
  <Reference Include="VRage.Math" HintPath="$(GameFolder)\VRage.Math.dll" Private="false" />
</ItemGroup>
```

The compiler names the DLL when one is missing (CS0012). CS1061 for a member that does exist can have the same cause, when it comes from a base class in another DLL.

Don't guess the game's members from memory. Look them up in these DLLs, for example with ILSpy:

```
dotnet tool install ilspycmd --tool-path tools
tools\ilspycmd -t Sandbox.Game.Entities.MyCubeGrid <GameFolder>\Sandbox.Game.dll
tools\ilspycmd -p -o decompiled <GameFolder>\Sandbox.Game.dll
```

The first one shows one class and needs its full name. The second one writes everything to files that you can search. Keep those files out of the plugin and its repository, because they are the game's code.

## The game's thread

The game's objects can only be used on the thread that runs the game. You are on it in `WorldLoaded`, `WorldClosing`, player and chat events, commands until their first `await`, and pages. Everywhere else:

```csharp
var grids = await server.RunOnGameThreadAsync(() => MyEntities.GetEntities().OfType<MyCubeGrid>().Count());
```

- Return plain values from it, such as numbers and names, not the game's objects.
- Everything that runs there takes time from the game, which has about 16 ms for each step. Do long searches seldom, and web requests and files elsewhere.
- Never wait for it with `.Result` or `.Wait()`. The game's thread may be waiting for you.
- The manager can restart a server whose game thread doesn't answer for 3 minutes.
- Use `MySession.Static` and the like only from `WorldLoaded` until `WorldClosing`.

- The game often knows a player by an identity number. `MySession.Static.Players.TryGetSteamId(identityId)` gives the Steam ID, or 0 when it isn't a player.

## Harmony patches

Use the server's Harmony, which is version 2.4.3. The package is only for the compiler:

```xml
<PackageReference Include="Lib.Harmony" Version="2.4.3" ExcludeAssets="runtime" />
```

```csharp
public sealed class MyPlugin(IPluginInfo info, ILog log) : ServerPlugin
{
    protected override Task StartingAsync()
    {
        SavePatch.Log = log;
        new Harmony(info.Id).PatchAll(typeof(MyPlugin).Assembly);
        return Task.CompletedTask;
    }
}

// The types after the name choose between methods with the same name.
[HarmonyPatch(typeof(MySession), nameof(MySession.Save), typeof(string), typeof(Action<SaveProgress>))]
internal static class SavePatch
{
    internal static ILog? Log;

    private static void Postfix(bool __result)
    {
        try
        {
            Log?.Info($"The game saved: {__result}");
        }
        catch (Exception ex)
        {
            Log?.Error("Couldn't handle the save", ex);
        }
    }
}
```

- For a method that isn't public, write its name as text instead of `nameof`.

- Name the plugin's assembly and use the plugin's id, as above.
- Patch in `StartingAsync` to be there when the game starts. Patching a class runs its static constructor. When that needs a game that is already running, patch in `WorldLoaded` instead.
- An exception in a patch goes into the game's code and can crash the server. Catch it and log it.
- Patch methods are static, so they need a static field for what they use. Set it before patching.
- A prefix that returns `false` skips the game's method, also for other plugins. Prefer a postfix.
- Test a patch by seeing it run. A very small method can be built into the ones that call it, and its patch then never runs, without an error. Patch a caller instead.
- When the plugin is still useful without the patch, catch an exception from `PatchAll`, log it, and go on.
