using System.Text.Json;
using IgniteAPI.Links;
using IgniteAPI.Machines;

// Stands in for a game server in the manager's tests. With a link it behaves like IgniteSE1, and without one it is
// a plain console program that echoes its input.
if (args.Contains("--crash"))
    return 3;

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

        default:
            throw new InvalidOperationException("Unknown request.");
    }
};

_ = link.RunAsync(CancellationToken.None);
var startGame = Environment.GetEnvironmentVariable(LinkEnvironment.StartGame) == "1";
link.ReportState(startGame ? ServerState.Running : ServerState.Ready);
link.Send("custom", new { hello = "world" });
return await exit.Task;
