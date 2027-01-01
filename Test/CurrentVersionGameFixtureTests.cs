using Treachery.Shared;

namespace Treachery.Test;

[TestClass]
public sealed class CurrentVersionGameFixtureTests
{
    [TestMethod]
    public void EmptyCurrentVersionStateCanBeLoaded()
    {
        var state = GameState.GetStateAsString(new Game());

        var game = CurrentVersionGameFixture.ReplayUntil(state, 0);

        Assert.AreEqual(Game.LatestVersion, game.Version);
        Assert.IsEmpty(game.History);
    }

    [TestMethod]
    public async Task CompressedStatePreservesLargePolymorphicHistory()
    {
        var game = new Game();
        for (var i = 0; i < 20_000; i++)
        {
            game.History.Add(new Bid { Amount = i, _karmaCardId = i % 10 });
            game.History.Add(new EndPhase());
        }

        var compressed = await GameState.GetCompressedStateAsync(game);
        var snapshot = await GameState.LoadCompressedAsync(compressed);
        var json = GameState.GetStateAsString(game);

        Assert.IsGreaterThan(4_000_000, json.Length);
        Assert.IsLessThan(json.Length / 10, compressed.Length);
        Assert.AreEqual(json, Utilities.Serialize(snapshot));
    }

    [TestMethod]
    public void OlderStateIsRejectedExplicitly()
    {
        var state = new GameState { Version = Game.LatestVersion - 1 };
        var stateData = Utilities.Serialize(state);

        var exception = Assert.ThrowsExactly<ArgumentException>(
            () => CurrentVersionGameFixture.ReplayUntil(stateData, 0));

        Assert.Contains("is not supported", exception.Message);
    }
}
