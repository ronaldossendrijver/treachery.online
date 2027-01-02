namespace Treachery.Test;

[TestClass]
public sealed class BasicBotMovementTests
{
    [TestMethod]
    public void BotDoesNotMoveIntoHiddenMobileStrongholdOccupiedByAlly()
    {
        var game = new Game();
        var guild = new Player(game, Faction.Orange);
        var ix = new Player(game, Faction.Purple);
        game.Players.AddRange([guild, ix]);
        guild.Ally = ix.Faction;
        ix.Ally = guild.Faction;

        var source = game.Map.Carthag;
        var destination = game.Map.HiddenMobileStronghold;
        destination.PointAt(game, source);
        guild.AddForces(source, 4, false);

        var bot = new TestableBasicBot(game, guild);
        var battalion = guild.ForcesInLocations[source];
        Assert.IsNotNull(bot.CreateMove(destination, source, battalion));

        ix.AddForces(destination, 2, false);

        Assert.IsNull(bot.CreateMove(destination, source, battalion));
    }

    [TestMethod]
    public void SecondEditionBlueBotOnlyConstructsMovesThatKeepFightersAndAdvisorsApart()
    {
        var game = new Game();
        game.Rules.AddRange(Game.RulesetDefinition[Ruleset.SecondEdition]);
        var blue = new Player(game, Faction.Blue);
        var green = new Player(game, Faction.Green);
        game.Players.AddRange([blue, green]);

        var source = game.Map.LocationLookup.Find(43)!;
        var destination = game.Map.Arrakeen;
        green.AddForces(destination, 10, false);
        blue.AddForces(source, 2, false);
        blue.AddSpecialForces(source, 2, false);
        blue.AddSpecialForces(destination, 1, false);

        var bot = new TestableBasicBot(game, blue);
        var fighters = new Battalion(Faction.Blue, 2, 0, source);
        var advisors = new Battalion(Faction.Blue, 0, 2, source);

        Assert.IsNull(bot.CreateMove(destination, source, fighters));

        var advisorMove = bot.CreateMove(destination, source, advisors);
        Assert.IsNotNull(advisorMove);
        Assert.IsTrue(advisorMove.AsAdvisors);
    }

    private sealed class TestableBasicBot(Game game, Player player)
        : BasicBot(game, player, BotParameters.GetDefaultParameters(player.Faction))
    {
        public MovedBattalion? CreateMove(Location to, Location from, Battalion battalion)
            => ConstructMove(to, from, battalion);
    }
}
