using System.Text.Json;
using Torch2.API.Links;
using Torch2.API.Machines;
using Torch2.API.Models.SE1;
using Torch2.API.Plugins;

// Stands in for a game server in the manager's tests. With a link it behaves like Torch2.SE1, and without one it is
// a plain console program that echoes its input.
if (args.Contains("--crash"))
    return 3;

// Describes the world settings of the game in a folder, which for a fake game is a text file with the answer.
if (args is [SE1WorldSettings.DescribeArgument, var gameFolder, var output])
{
    File.Copy(Path.Combine(gameFolder, "DedicatedServer64", "VRage.Game.dll"), output, overwrite: true);
    return 0;
}

if (!LinkClient.IsManaged)
{
    Console.WriteLine("ready " + string.Join(' ', args));
    while (Console.ReadLine() is { } line)
    {
        if (line == "quit")
            return 0;
        Console.WriteLine("echo " + line);
    }

    // Standard input closes when the manager goes away. Real programs keep running, so this one does too.
    Thread.Sleep(Timeout.Infinite);
}

var exit = new TaskCompletionSource<int>();
var link = LinkClient.FromEnvironment();
link.RequestReceived = async (name, payload) =>
{
    switch (name)
    {
        case LinkNames.Settings:
            link.Send("settings", payload);
            return null;

        case LinkNames.Start:
            link.Send("start", payload);
            link.ReportState(ServerState.Running);
            return null;

        case LinkNames.Stop when Environment.GetEnvironmentVariable("FAKE_IGNORE_STOP") == "1":
            // A report from just before the stop can arrive after it.
            link.ReportState(ServerState.Running);
            return null;

        case LinkNames.Stop:
            link.ReportState(ServerState.Stopping);
            _ = Task.Delay(200).ContinueWith(_ => exit.TrySetResult(0));
            return null;

        case LinkNames.Command:
            var command = payload.Deserialize<LinkCommand>(MachineProtocol.JsonOptions)!;
            if (command.Path == "test.crash")
                _ = Task.Delay(100).ContinueWith(_ => exit.TrySetResult(1));
            if (command.Path == "test.slow")
                await Task.Delay(1500);
            if (command.Path == "test.fail")
                throw new InvalidOperationException("It broke.");
            return command.Path + " " + command.Args.GetRawText();

        case "copy":
            // Like a real save, this changes the world before it is copied.
            var world = payload.GetProperty("world").GetString()!;
            File.WriteAllText(Path.Combine(world, "world.txt"), "saved while running");
            if (Environment.GetEnvironmentVariable("FAKE_FAIL_COPY") == "1")
                throw new InvalidOperationException("The disk is on fire.");
            foreach (var file in Directory.GetFiles(world))
                File.Copy(file, Path.Combine(payload.GetProperty("destination").GetString()!, Path.GetFileName(file)));
            return null;

        case "ask":
            return await link.RequestAsync(payload.GetString()!, 21);

        case "plugins":
            // Says what the test wants it to say about its plugins.
            link.Send(ServerEvents.Plugins, payload);
            return null;

        case PluginRequests.SaveSettings:
            link.Send("saved", payload);
            return null;

        case PluginRequests.Call:
            return payload.Deserialize<PluginCall>(MachineProtocol.JsonOptions)!.Payload.GetInt32() * 2;

        case "restart me":
            return await link.RequestAsync(LinkNames.Restart, null);

        case LinkNames.Alive:
            link.Send(LinkNames.Alive, payload);
            return null;

        case MachineOperations.GetPlayers:
            return new PlayerList { Players = [new() { Id = "7", Name = "Ann", IsOnline = true, Actions = ["kick"] }] };

        case "announce":
            link.Send("announced", payload);
            return 2;

        default:
            throw new InvalidOperationException("Unknown request.");
    }
};

_ = link.RunAsync(CancellationToken.None);
var startGame = Environment.GetEnvironmentVariable(LinkEnvironment.StartGame) == "1";
link.ReportState(startGame ? ServerState.Running : ServerState.Ready);
link.Send("custom", new { hello = "world" });
return await exit.Task;
