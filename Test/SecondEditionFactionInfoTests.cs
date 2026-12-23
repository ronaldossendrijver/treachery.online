namespace Treachery.Test;

[TestClass]
public sealed class SecondEditionFactionInfoTests
{
    [TestMethod]
    [DataRow(Faction.Green, "without waiting for your other leaders", "must be revived like any other leader")]
    [DataRow(Faction.Black, "take one random treachery card from each opponent", "you keep all traitors you draw")]
    [DataRow(Faction.Yellow, "Start with 4", "Start with 3")]
    [DataRow(Faction.Yellow, "let your ally ride", "you and your ally automatically win the game")]
    [DataRow(Faction.Red, "strength bonuses in battle", "revival of up to 3 extra")]
    [DataRow(Faction.Orange, "Start with 8", "Start with 5")]
    [DataRow(Faction.Orange, "at least as many strongholds as any opponent", "automatically win the game")]
    [DataRow(Faction.Orange, "paid shipment from reserves during setup", "5 tokens in")]
    [DataRow(Faction.Blue, "a weapon or defense category", "<i>specific</i> special card")]
    [DataRow(Faction.Blue, "must remain advisors when moving", "Advisors moving into an unoccupied territory become fighters")]
    public void FactionSheetsDescribeTheApplicableEdition(Faction faction, string secondEditionText, string firstEditionText)
    {
        var game = new Game();
        game.Rules.AddRange(Game.RulesetDefinition[Ruleset.AdvancedGame]);
        var firstEdition = DefaultSkin.Default.GetFactionInfo_HTML(game, faction);
        Assert.Contains(firstEditionText, firstEdition);
        Assert.DoesNotContain(secondEditionText, firstEdition);

        game.Rules.Clear();
        game.Rules.AddRange(Game.RulesetDefinition[Ruleset.SecondEdition]);
        var secondEdition = DefaultSkin.SecondEdition.GetFactionInfo_HTML(game, faction);
        Assert.Contains(secondEditionText, secondEdition);
        Assert.DoesNotContain(firstEditionText, secondEdition);
    }

    [TestMethod]
    public void ClassicSpiceDialingDoesNotAdvertiseSpiceStrengthBonuses()
    {
        var game = new Game();
        game.Rules.AddRange(Game.RulesetDefinition[Ruleset.SecondEdition]);
        Game.SelectClassicSpiceDialing(game.Rules, true);

        var fremen = DefaultSkin.SecondEdition.GetFactionInfo_HTML(game, Faction.Yellow);
        var emperor = DefaultSkin.SecondEdition.GetFactionInfo_HTML(game, Faction.Red);
        Assert.Contains("count at full strength", fremen);
        Assert.DoesNotContain("strength bonus for your force dial", fremen);
        Assert.DoesNotContain("strength bonuses in battle", emperor);
        Assert.Contains("cannot pay for extra revivals", emperor);
    }
}
