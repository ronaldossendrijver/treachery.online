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
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Treachery.Shared;
using Treachery.Shared.Model;

namespace Treachery.Test;

[TestClass]
public class AmbassadorActivatedTests
{
    [TestMethod]
    [DoNotParallelize]
    [DataRow(Ambassador.Green, Ambassador.None)]
    [DataRow(Ambassador.Blue, Ambassador.Green)]
    public void ConfirmOnlySubmitsABlueSelectionForTheBlueAmbassador(
        Ambassador placedAmbassador, Ambassador expectedSelection)
    {
        var game = new Game();
        game.Players.Add(new Player(game, Faction.Pink));
        game.Players.Add(new Player(game, Faction.Red));
        var location = game.Map.Arrakeen;
        game.AmbassadorsOnPlanet.Add(location.Territory, placedAmbassador);
        typeof(Game).GetProperty(nameof(Game.UnassignedAmbassadors))!
            .SetValue(game, new Deck<Ambassador>([Ambassador.Green, Ambassador.Red], new LoggedRandom()));
        var intrusions = (Queue<Intrusion>)typeof(Game)
            .GetProperty("Intrusions", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(game)!;
        intrusions.Enqueue(new Intrusion(new Shipment(game, Faction.Red) { To = location }, IntrusionType.Ambassador));

        using var test = new ComponentTestContext(game, Faction.Pink);
        var component = test.RenderContext.Render<AmbassadorActivatedComponent>();

        component.Find(".ui-btn-confirm").Click();

        var submitted = test.Client.ReceivedCalls()
            .SelectMany(call => call.GetArguments())
            .OfType<AmbassadorActivated>()
            .Single();
        Assert.AreEqual(expectedSelection, submitted.BlueSelectedAmbassador);

        var historical = new AmbassadorActivated(game, Faction.Pink)
        {
            BlueSelectedAmbassador = Ambassador.Green,
            YellowOrOrangeTo = null,
            GreyCard = null
        };
        HistoricalGameEventComparer.AssertEquivalent(historical, submitted, "Historical ambassador activation");

        if (placedAmbassador == Ambassador.Blue)
        {
            historical.BlueSelectedAmbassador = Ambassador.Red;
            Assert.IsFalse(HistoricalGameEventComparer.AreEquivalent(historical, submitted));
        }
    }

    [TestMethod]
    public void FremenAmbassadorOnlyAllowsVisibleAttachedLocations()
    {
        var game = new Game();
        var player = new Player(game, Faction.Pink);
        game.Players.Add(player);

        var undiscoveredStronghold = game.Map.Jacurutu;
        var hiddenMobileStronghold = game.Map.HiddenMobileStronghold;

        var targetsBeforeDiscovery = AmbassadorActivated.ValidYellowTargets(game, player).ToArray();

        Assert.IsFalse(targetsBeforeDiscovery.Contains(undiscoveredStronghold));
        Assert.IsFalse(targetsBeforeDiscovery.Contains(hiddenMobileStronghold));

        undiscoveredStronghold.PointAt(game, game.Map.TheGreatFlat);
        hiddenMobileStronghold.PointAt(game, game.Map.Arrakeen);

        var targetsAfterDiscovery = AmbassadorActivated.ValidYellowTargets(game, player).ToArray();

        Assert.IsTrue(targetsAfterDiscovery.Contains(undiscoveredStronghold));
        Assert.IsTrue(targetsAfterDiscovery.Contains(hiddenMobileStronghold));
    }
}
