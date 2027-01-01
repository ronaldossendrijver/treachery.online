using System.Reflection;

namespace Treachery.Test;

[TestClass]
public sealed class BiddingTests
{
    [TestMethod]
    public async Task BiddingPanelStopsRenderingWhenTheGameIsCleared()
    {
        var game = new Game();
        Set(game, nameof(Game.CurrentMainPhase), MainPhase.Bidding);
        Set(game, nameof(Game.CurrentPhase), Phase.Bidding);
        Set(game, nameof(Game.CurrentAuctionType), AuctionType.Normal);
        Set(game, nameof(Game.CardsOnAuction), new Deck<TreacheryCard>([TreacheryCardManager.Items.First()], new LoggedRandom()));
        using var test = new ComponentTestContext(game);

        var panel = test.RenderContext.Render<NormalBiddingPanel>();
        Assert.AreEqual("Auction", panel.Find(".bid-panel-eyebrow").TextContent);

        test.Client.Game.Returns((Game?)null);
        await panel.InvokeAsync(() => test.Client.RefreshHandler += Raise.Event<Action>());

        Assert.AreEqual(0, panel.FindAll(".bid-panel").Count);
    }

    [TestMethod]
    public void EndsBiddingAndReturnsAuctionCardsWhenNoFactionCanBid()
    {
        var game = new Game();
        game.Rules.Add(Rule.GreySwappingCardOnBid);
        var random = new LoggedRandom();
        Set(game, "Random", random);
        var players = new[] { new Player(game, Faction.Grey), new Player(game, Faction.Green) };
        game.Players.AddRange(players);

        var cards = TreacheryCardManager.Items.Take(9).ToArray();
        for (var playerIndex = 0; playerIndex < players.Length; playerIndex++)
            players[playerIndex].TreacheryCards.AddRange(cards.Skip(playerIndex * 4).Take(4));

        var auctionCard = cards[8];
        var cardsOnAuction = new Deck<TreacheryCard>([auctionCard], random);
        var treacheryDeck = new Deck<TreacheryCard>(random);
        Set(game, nameof(Game.CardsOnAuction), cardsOnAuction);
        Set(game, nameof(Game.TreacheryDeck), treacheryDeck);
        Set(game, nameof(Game.CurrentMainPhase), MainPhase.Bidding);
        Set(game, nameof(Game.CurrentPhase), Phase.Bidding);

        Invoke(game, "DetermineNextStepAfterCardWasSold");

        Assert.AreEqual(Phase.BiddingReport, game.CurrentPhase);
        Assert.IsTrue(cardsOnAuction.IsEmpty);
        Assert.AreSame(auctionCard, treacheryDeck.Top);
    }

    private static void Set(Game game, string propertyName, object value)
    {
        typeof(Game).GetProperty(propertyName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .SetValue(game, value);
    }

    private static void Invoke(Game game, string methodName)
    {
        typeof(Game).GetMethod(methodName, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!
            .Invoke(game, null);
    }
}
