/*
 * Copyright (C) 2020-2025 Ronald Ossendrijver (admin@treachery.online)
 * This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. This
 * program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details. You should have
 * received a copy of the GNU General Public License along with this program. If not, see <http://www.gnu.org/licenses/>.
 */


namespace Treachery.Shared;

public class KarmaMonster : GameEvent
{
    #region Construction

    public KarmaMonster(Game game, Faction initiator) : base(game, initiator)
    {
    }

    public KarmaMonster()
    {
    }

    #endregion Construction

    #region Properties

    private readonly int _territoryId;
    public bool UseLastSpiceTerritories { get; set; }
    public int PowerCardId { get; set; } = -1;

    [JsonIgnore]
    public Territory? Territory
    {
        get => Game.Map.TerritoryLookup.Find(_territoryId);
        init => _territoryId = Game.Map.TerritoryLookup.GetId(value);
    }

    #endregion Properties

    #region Validation

    public override Message? Validate()
    {
        if (Game.Applicable(Rule.SE_Karama) && (!Karma.IsValidPowerCard(Game, Player, PowerCardId) ||
            Player.SpecialKarmaPowerUsed || Initiator != Faction.Yellow))
            return Message.Express("Bless the Maker is unavailable");
        if (Game.Applicable(Rule.SE_FremenWorms) && UseLastSpiceTerritories && Game.LatestSpiceCardA?.BlowLocations.Any() != true)
            return Message.Express("There is no previous spice blow to summon a worm to");
        return null;
    }

    public static IEnumerable<Territory> ValidTargets(Game g)
    {
        return g.Map.Territories(false).Where(t => !t.IsProtectedFromWorm);
    }

    #endregion Validation

    #region Execution

    protected override void ExecuteConcreteEvent()
    {
        Game.Discard(Player, Game.Applicable(Rule.SE_Karama)
            ? Karma.PowerCard(Game, Player, PowerCardId)
            : Karma.ValidKarmaCards(Game, Player).FirstOrDefault());
        Player.SpecialKarmaPowerUsed = true;
        Log();
        Game.Stone(Milestone.Karma);
        if (Game.Applicable(Rule.SE_FremenWorms))
        {
            Game.CallSecondEditionSandworm(UseLastSpiceTerritories);
            return;
        }
        Game.NumberOfMonsters++;
        Game.LetMonsterAppear(Territory, false);

        if (Game.CurrentPhase == Phase.BlowReport) Game.Enter(Phase.AllianceB);
    }

    public override Message GetMessage()
    {
        return Game.Applicable(Rule.SE_FremenWorms)
            ? Message.Express(Initiator, " invoke Bless the Maker")
            : Message.Express("Using ", TreacheryCardType.Karma, ", ", Initiator, " send ", Concept.Monster, " to ", Territory);
    }

    #endregion Execution
}