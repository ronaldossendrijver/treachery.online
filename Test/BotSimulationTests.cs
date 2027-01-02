/*
 * Copyright (C) 2020-2025 Ronald Ossendrijver (admin@treachery.online)
 * This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. This
 * program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details. You should have
 * received a copy of the GNU General Public License along with this program. If not, see <http://www.gnu.org/licenses/>.
 */

namespace Treachery.Test;

[TestClass]
public class BotSimulationTests : GameSimulationTestBase
{
    [TestMethod]
    [DoNotParallelize]
    public void TestBots()
    {
        RunBotTests(Ruleset.AllExpansionsAdvancedGame, 8192, 10, 10);
    }

    [TestMethod]
    [DoNotParallelize]
    public void TestSecondEditionBots()
    {
        RunBotTests(Ruleset.SecondEdition, 4096, 10, 30);
        RunBotTests(Ruleset.SecondEdition, 1024, 10, 30, classicSpiceDialing: true);
    }

    [TestMethod]
    public void BotReportsAnErrorEvenWhenItRecovers()
    {
        var game = new Game();
        var bot = new ThrowingBot(game, new Player(game, Faction.Green));
        var errors = new List<string>();
        bot.ErrorReported += errors.Add;

        Assert.IsNull(bot.DetermineEndPhaseAction([typeof(EndPhase)]));
        Assert.HasCount(1, errors);
        Assert.Contains("Test decision error.", errors[0]);
    }

    private sealed class ThrowingBot(Game game, Player player)
        : BasicBot(game, player, BotParameters.GetDefaultParameters(player.Faction))
    {
        protected override EndPhase DetermineEndPhase() => throw new InvalidOperationException("Test decision error.");
    }
}
