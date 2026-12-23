namespace Treachery.Test;

[TestClass]
public sealed class HarkonnenStartingTraitorTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void InitialDrawUsesReturnedTraitorsOnlyWhenDrawingLast(bool drawLast)
    {
        var game = StartSetup(drawLast ? [Rule.HarkonnenDrawsTraitorsLast] : [], Faction.Black, Faction.Green, Faction.Red);
        var harkonnen = game.GetPlayer(Faction.Black)!;
        var green = game.GetPlayer(Faction.Green)!;
        var red = game.GetPlayer(Faction.Red)!;

        Assert.AreEqual(Phase.SelectingTraitors, game.CurrentPhase);
        Assert.AreEqual(drawLast ? 0 : 4, harkonnen.Traitors.Count);
        SelectTraitor(game, green);
        Assert.AreEqual(Phase.SelectingTraitors, game.CurrentPhase);
        Assert.AreEqual(drawLast ? 0 : 4, harkonnen.Traitors.Count);
        SelectTraitor(game, red);

        Assert.AreNotEqual(Phase.SelectingTraitors, game.CurrentPhase);
        Assert.HasCount(4, harkonnen.Traitors);
        Assert.HasCount(1, green.Traitors);
        Assert.HasCount(1, red.Traitors);
        Assert.IsFalse(harkonnen.Traitors.Intersect(green.Traitors.Concat(red.Traitors)).Any());
        Assert.AreEqual(drawLast, harkonnen.Traitors.Intersect(green.DiscardedTraitors.Concat(red.DiscardedTraitors)).Any());
        foreach (var player in new[] { green, red })
        foreach (var discarded in player.DiscardedTraitors)
            Assert.AreEqual(!drawLast, player.KnownNonTraitors.Contains(discarded));
    }

    [TestMethod]
    [DataRow(Rule.BlackMulligan, Phase.BlackMulligan)]
    [DataRow(Rule.SE_HarkonnenRedraw, Phase.HarkonnenRedrawingTraitors)]
    public void HarkonnenMayStillAdjustItsHandAfterTheLateDraw(Rule adjustment, Phase phase)
    {
        var game = StartSetup([Rule.HarkonnenDrawsTraitorsLast, adjustment], Faction.Black, Faction.Green);
        var green = game.GetPlayer(Faction.Green)!;
        var harkonnen = game.GetPlayer(Faction.Black)!;

        Assert.AreEqual(Phase.SelectingTraitors, game.CurrentPhase);
        SelectTraitor(game, green);
        Assert.AreEqual(phase, game.CurrentPhase);
        Assert.HasCount(4, harkonnen.Traitors);

        GameEvent pass = adjustment == Rule.BlackMulligan
            ? new MulliganPerformed(game, Faction.Black) { Passed = true }
            : new HarkonnenTraitorsRedrawn(game, Faction.Black) { Passed = true };
        Assert.IsNull(pass.Execute(true, true));

        Assert.AreNotEqual(phase, game.CurrentPhase);
        Assert.AreNotEqual(Phase.SelectingTraitors, game.CurrentPhase);
        Assert.HasCount(1, green.Traitors);
        Assert.HasCount(4, harkonnen.Traitors);
    }

    [TestMethod]
    public void SetupContinuesWhenOnlyHarkonnenAndTleilaxuArePlaying()
    {
        var game = StartSetup([Rule.HarkonnenDrawsTraitorsLast], Faction.Black, Faction.Purple);
        var harkonnen = game.GetPlayer(Faction.Black)!;
        var tleilaxu = game.GetPlayer(Faction.Purple)!;

        Assert.AreNotEqual(Phase.SelectingTraitors, game.CurrentPhase);
        Assert.HasCount(4, harkonnen.Traitors);
        Assert.HasCount(3, tleilaxu.FaceDancers);
        Assert.IsFalse(harkonnen.Traitors.Intersect(tleilaxu.FaceDancers).Any());
    }

    private static void SelectTraitor(Game game, Player player)
    {
        Assert.HasCount(4, player.Traitors);
        var selection = new TraitorsSelected(game, player.Faction) { SelectedTraitor = player.Traitors.First() };
        Assert.IsNull(selection.Execute(true, true));
    }

    private static Game StartSetup(List<Rule> rules, params Faction[] factions)
    {
        var game = new Game();
        var start = new EstablishPlayers(game, Faction.None)
        {
            Seed = 85,
            Settings = new GameSettings
            {
                InitialRules = [Rule.FillWithBots, .. rules],
                AllowedFactionsInPlay = [.. factions],
                NumberOfPlayers = factions.Length,
                MaximumTurns = 10
            }
        };
        Assert.IsNull(start.Execute(true, true));
        Assert.AreEqual(Phase.TradingFactions, game.CurrentPhase);
        Assert.IsNull(new EndPhase(game, Faction.None).Execute(true, true));
        return game;
    }
}
