/*
 * Copyright (C) 2020-2025 Ronald Ossendrijver (admin@treachery.online)
 * This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. This
 * program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details. You should have
 * received a copy of the GNU General Public License along with this program. If not, see <http://www.gnu.org/licenses/>.
 */

using System.Linq;
using System.Reflection;
using Bunit;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NSubstitute;
using Treachery.Client.GameEventComponents;
using Treachery.Client.GenericComponents;
using Treachery.Shared;
using Treachery.Shared.Model;

namespace Treachery.Test;

[TestClass]
[DoNotParallelize]
public class RevivalTests
{
    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void FremenCanSelectEmperorFundedRevivalsAfterFreeRevivalOnlyWhenRulesAllow(bool secondEdition)
    {
        var game = new Game();
        if (secondEdition) game.Rules.Add(Rule.SE_EmperorAlliance);
        var fremen = new Player(game, Faction.Yellow) { Ally = Faction.Red, ForcesKilled = 5 };
        var emperor = new Player(game, Faction.Red) { Ally = Faction.Yellow, Resources = 6 };
        game.Players.AddRange([fremen, emperor]);
        Assert.IsNull(new AllyPermission(game, Faction.Red) { RedWillPayForExtraRevival = 3 }.Execute(false, true));

        game.ClaimFreeRevival(fremen);

        using var test = new ComponentTestContext(game, Faction.Yellow);
        var component = test.RenderContext.Render<RevivalComponent>();
        var pickers = component.FindComponents<SelectForcesComponent>();

        if (secondEdition)
        {
            Assert.IsEmpty(pickers);
            Assert.DoesNotContain("Revival cost for Emperor", component.Markup);
        }
        else
        {
            var picker = pickers.Single();
            Assert.IsFalse(picker.Instance.Special);
            Assert.AreEqual(2, picker.Instance.Max);

            picker.Find(".arrow-up").Click();
            component.Find("button.ui-btn-confirm").Click();

            _ = test.Client.Received(1).RequestGameEvent(Arg.Is<Revival>(r =>
                r.AmountOfForces == 0 && r.ExtraForcesPaidByRed == 1));
        }
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public void AlliancePanelOnlyOffersEmperorFundedRevivalsWhenRulesAllow(bool secondEdition)
    {
        var game = new Game();
        if (secondEdition) game.Rules.AddRange(Game.RulesetDefinition[Ruleset.SecondEdition]);
        game.Players.AddRange([
            new Player(game, Faction.Red) { Ally = Faction.Yellow },
            new Player(game, Faction.Yellow) { Ally = Faction.Red }
        ]);

        using var test = new ComponentTestContext(game, Faction.Red);
        var component = test.RenderContext.Render<AllyPermissionComponent>();

        Assert.AreEqual(!secondEdition, component.Markup.Contains("How many revivals will you pay"));
    }

    [TestMethod]
    public void FremenAlliancePanelCanGrantSecondEditionWormRidesAndStormPrescience()
    {
        var game = new Game();
        game.Rules.AddRange(Game.RulesetDefinition[Ruleset.SecondEdition]);
        game.Players.AddRange([
            new Player(game, Faction.Yellow) { Ally = Faction.Red },
            new Player(game, Faction.Red) { Ally = Faction.Yellow }
        ]);
        Assert.IsNull(new AllyPermission(game, Faction.Yellow).Execute(false, true));

        using var test = new ComponentTestContext(game, Faction.Yellow);
        var component = test.RenderContext.Render<AllyPermissionComponent>();
        foreach (var label in new[] { "Allow worm rides", "Share storm knowledge" })
        {
            component.FindAll("label.ui-form-check-label").Single(element => element.TextContent.Contains(label))
                .ParentElement!.QuerySelector("input[type=checkbox]")!.Change(true);
        }

        component.Find("button.ui-btn-confirm").Click();

        _ = test.Client.Received(1).RequestGameEvent(Arg.Is<AllyPermission>(permission =>
            permission.YellowAllowsWormRide && permission.YellowSharesPrescience));
    }

    [TestMethod]
    [DataRow(169, false, true)]
    [DataRow(195, false, true)]
    [DataRow(196, false, false)]
    [DataRow(196, true, false)]
    public void RevivingAlreadyRevivedLeaderPreservesHistoricalValidation(int version, bool secondEdition, bool allowed)
    {
        var game = new Game(version, new Participation());
        if (secondEdition) game.Rules.AddRange(Game.RulesetDefinition[Ruleset.SecondEdition]);
        var player = new Player(game, Faction.Purple) { Resources = 100, ForcesKilled = 4 };
        player.AssignLeaders(game);
        game.Players.Add(player);
        var leader = player.Leaders.First();
        game.LeaderState[leader].DeathCounter = 1;
        var revival = new Revival(game, player.Faction) { Hero = leader, AmountOfForces = 1 };

        Assert.IsNull(revival.Validate());
        game.LeaderState[leader].Revive();

        Assert.AreEqual(allowed, revival.Validate() == null);
    }

    [TestMethod]
    [DataRow(169, true)]
    [DataRow(195, true)]
    [DataRow(196, false)]
    public void NegativeRevivalAmountPreservesHistoricalValidation(int version, bool allowed)
    {
        var game = new Game(version, new Participation());
        var player = new Player(game, Faction.Black) { Resources = 100 };
        game.Players.Add(player);
        var revival = new Revival(game, player.Faction) { AmountOfForces = -1 };

        Assert.AreEqual(allowed, revival.Validate() == null);
    }

    [TestMethod]
    public void NonPurplePlayerCannotReviveMultipleLeadersInOneTurn()
    {
        var game = new Game();
        var player = new Player(game, Faction.Black)
        {
            Resources = 100
        };
        game.Players.Add(player);
        game.LeaderRevivalsThisTurn[player.Faction] = 1;

        var revival = new Revival(game, player.Faction)
        {
            Hero = LeaderManager.Leaders.First(leader => leader.Faction == player.Faction)
        };

        Assert.IsNotNull(revival.Validate());
    }

    [TestMethod]
    public void NonPurplePlayerCanReviveForcesAfterRevivingLeaderInSameTurn()
    {
        var game = new Game();
        var player = new Player(game, Faction.Black)
        {
            Resources = 100,
            ForcesKilled = 5
        };
        game.Players.Add(player);
        game.LeaderRevivalsThisTurn[player.Faction] = 1;

        var revival = new Revival(game, player.Faction)
        {
            Hero = null,
            AmountOfForces = 1
        };

        Assert.IsNull(revival.Validate());
    }

    [TestMethod]
    public void AutoClaimedSpecialForcePreventsManualRevivalOfAnotherSpecialForce()
    {
        var game = new Game();
        var player = new Player(game, Faction.Red)
        {
            SpecialForcesKilled = 2
        };
        game.Players.Add(player);

        game.ClaimFreeRevival(player);

        var revival = new Revival(game, player.Faction)
        {
            AmountOfSpecialForces = 1
        };

        Assert.IsNotNull(revival.Validate());
        Assert.AreEqual(1, player.SpecialForcesKilled);
    }

    [TestMethod]
    [DataRow(Game.LatestVersion, TerrorType.Assassination, false)]
    [DataRow(Game.LatestVersion, TerrorType.Extortion, true)]
    [DataRow(198, TerrorType.Assassination, true)]
    public void RevivalIntrusionOnlyResumesAnAvailableSkillChoice(int version, TerrorType terror, bool skillChoiceRemains)
    {
        var game = new Game(version, new Participation()) { CurrentMainPhase = MainPhase.Resurrection };
        game.Rules.AddRange([Rule.Homeworlds, Rule.LeaderSkills]);
        var random = new LoggedRandom(1031117981);
        LeaderSkill[] skills = [LeaderSkill.Adept, LeaderSkill.Graduate, LeaderSkill.Sandmaster];
        var skillDeck = new Deck<LeaderSkill>(skills, random);
        typeof(Game).GetProperty(nameof(Game.CurrentPhase))!.SetValue(game, Phase.Resurrection);
        typeof(Game).GetProperty(nameof(Game.SkillDeck))!.SetValue(game, skillDeck);
        typeof(Game).GetProperty("Random", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(game, random);

        var fremen = new Player(game, Faction.Yellow) { Resources = 10, SpecialForcesKilled = 1 };
        game.Players.AddRange([fremen, new Player(game, Faction.Cyan)]);
        var homeworld = game.Map.Homeworlds.Single(world => world.World == World.Yellow);
        fremen.InitializeHomeworld(homeworld, homeworld.Threshold, 0);
        var location = game.Map.Arrakeen;
        fremen.AddForces(location, 1, false);
        fremen.AssignLeaders(game);
        foreach (var deadLeader in fremen.Leaders)
            game.LeaderState[deadLeader].DeathCounter = 1;
        var leader = fremen.Leaders.First();
        game.TerrorOnPlanet.Add(terror, location.Territory);

        var revival = new Revival(game, Faction.Yellow)
        {
            Hero = leader,
            AssignSkill = true,
            AmountOfSpecialForces = 1,
            Location = location,
            NumberOfSpecialForcesInLocation = 1
        };
        Assert.IsNull(revival.Execute(true, true));
        Assert.AreEqual(Phase.TerrorTriggeredByRevival, game.CurrentPhase);

        Assert.IsNull(new TerrorRevealed(game, Faction.Cyan) { Type = terror }.Execute(true, true));
        Assert.AreEqual(terror != TerrorType.Assassination, game.IsAlive(leader));
        Assert.AreEqual(skillChoiceRemains ? Phase.AssigningSkill : Phase.Resurrection, game.CurrentPhase);

        if (skillChoiceRemains)
        {
            var skill = fremen.SkillsToChooseFrom.First();
            Assert.IsNull(new SkillAssigned(game, Faction.Yellow) { Leader = leader, Skill = skill }.Execute(true, true));
            Assert.AreEqual(skill, game.Skill(leader));
        }
        else
        {
            Assert.IsEmpty(fremen.SkillsToChooseFrom);
            Assert.IsNull(fremen.MostRecentlyRevivedLeader);
            CollectionAssert.AreEquivalent(skills, skillDeck.Items);
            Assert.AreEqual(LeaderSkill.None, game.Skill(leader));
            Assert.IsFalse(game.IsInFrontOfShield(leader));
        }

        Assert.AreEqual(Phase.Resurrection, game.CurrentPhase);
    }
}
