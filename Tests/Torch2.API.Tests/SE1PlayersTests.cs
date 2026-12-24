using System;
using System.Collections.Generic;
using Torch2.API.Machines;
using Torch2.API.Models.SE1;
using Xunit;

namespace Torch2.API.Tests;

/// <summary>The parts of the Players page that Space Engineers decides without a running game.</summary>
public class SE1PlayersTests
{
    private static readonly List<ServerPlayer> Players =
    [
        new() { Id = "76561198000000001", Name = "Ann" },
        new() { Id = "76561198000000002", Name = "Bob" },
        new() { Id = "76561198000000003", Name = "bob" },
        new() { Id = "76561198000000004" }
    ];

    [Theory]
    [InlineData("76561198000000002", "76561198000000002")]
    [InlineData(" ann ", "76561198000000001")]
    [InlineData("76561198000000009", "76561198000000009")]
    public void Find_TakesAnIdOrAName(string text, string id) => Assert.Equal(id, SE1Players.Find(Players, text).Id);

    [Theory]
    [InlineData("Bob", "More than one")]
    [InlineData("Carl", "no player")]
    [InlineData("12", "no player")]
    [InlineData(null, "no player")]
    public void Find_NeverGuesses(string? text, string problem) =>
        Assert.Contains(problem, Assert.Throws<InvalidOperationException>(() => SE1Players.Find(Players, text)).Message);

    [Theory]
    [InlineData("Player", 0)]
    [InlineData("Space Master", 3)]
    [InlineData("spacemaster", 3)]
    [InlineData("Admin", 4)]
    [InlineData("Owner", -1)]
    [InlineData("4", -1)]
    [InlineData(null, -1)]
    public void Rank_IsKnownByItsName(string? text, int index) => Assert.Equal(index, SE1Players.FindRank(text));

    [Theory]
    [InlineData("Ann", "Player", true, false, "rank kick ban")]
    [InlineData("Ann", "Player", false, true, "rank unban")]
    [InlineData("Ann", "Owner", true, false, "kick ban")]
    [InlineData("", "", false, true, "unban")]
    public void Actions_FitThePlayer(string name, string rank, bool online, bool banned, string actions) =>
        Assert.Equal(actions, string.Join(' ', SE1Players.Complete(new() { Id = "1", Name = name, Rank = rank, IsOnline = online, IsBanned = banned }).Actions));

    [Fact]
    public void Profile_IsOnlyForSteam()
    {
        Assert.Equal("https://steamcommunity.com/profiles/76561198000000001", SE1Players.Complete(new() { Id = "76561198000000001" }).ProfileUrl);
        Assert.Null(SE1Players.Complete(new() { Id = "2814600000000001" }).ProfileUrl);
    }
}

public class PlayerListTests
{
    [Fact]
    public void LongList_KeepsWhoMattersMost()
    {
        var now = DateTime.UtcNow;
        var players = new List<ServerPlayer>();
        for (var i = 0; i < PlayerList.Limit; i++)
            players.Add(new() { Id = $"{i}", SinceUtc = now.AddHours(-i) });
        Assert.False(PlayerList.Of(players).IsShortened);

        players.Add(new() { Id = "banned", IsBanned = true });
        players.Add(new() { Id = "online", IsOnline = true });
        var list = PlayerList.Of(players);
        Assert.True(list.IsShortened);
        Assert.Equal(["online", "banned", "0"], list.Players.GetRange(0, 3).ConvertAll(p => p.Id));
        Assert.Equal(PlayerList.Limit, list.Players.Count);
    }
}
