#nullable disable
#pragma warning disable CS8632

/*
 * Copyright (C) 2020-2025 Ronald Ossendrijver (admin@treachery.online)
 * This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. This
 * program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details. You should have
 * received a copy of the GNU General Public License along with this program. If not, see <http://www.gnu.org/licenses/>.
 */

namespace Treachery.Bots;

public partial class BasicBot
{
    protected virtual Move? DetermineMove()
    {
        LogInfo("DetermineMove()");

        if (Game.InOrangeCunningShipment) return new Move(Game, Faction) { Passed = true };

        var moved = DetermineMovedBattalion(true);

        if (moved == null) return new Move(Game, Faction) { Passed = true };

        var forces = new Dictionary<Location, Battalion>
        {
            { moved.From, moved.Battalion }
        };

        var result = new Move(Game, Faction) { Passed = false, To = moved.To, ForceLocations = forces, AsAdvisors = moved.AsAdvisors };

        var validationError = result.Validate();
        if (validationError != null)
        {
            ReportError("Invalid move candidate; passing instead: {0}", validationError);
            return new Move(Game, Faction) { Passed = true };
        }

        return result;
    }

    protected virtual Caravan? DetermineCaravan()
    {
        LogInfo("DetermineCaravan()");

        if (ForcesOnPlanet.Count(kvp => !kvp.Key.IsStronghold) <= 1) return null;

        var moved = DetermineMovedBattalion(false);

        if (moved == null) return null;

        var forces = new Dictionary<Location, Battalion>
        {
            { moved.From, moved.Battalion }
        };

        var result = new Caravan(Game, Faction) { Passed = false, To = moved.To, ForceLocations = forces, AsAdvisors = moved.AsAdvisors };

        DecidedShipmentAction = ShipmentDecision.None;

        if (!result.IsValid)
        {
            LogInfo(result.Validate());
            return null;
        }

        return result;
    }

    protected virtual MovedBattalion? DetermineMovedBattalion(bool includeLowPriorityMoves)
    {
        var winning = IAmWinning;
        LogInfo("DetermineMove(). AllIn: {0}, Winning: {1}.", LastTurn, winning);

        if (DecidedShipmentAction == ShipmentDecision.StrongholdNearResources && DecidedShipment?.To != null && Player.ForcesInLocations.TryGetValue(DecidedShipment.To, out Battalion value))
        {
            LogInfo("Move to spice");
            var toMove = value.Take(DecidedShipment.ForceAmount + DecidedShipment.SpecialForceAmount, Faction == Faction.Grey);

            if (FinalDestination != null && WithinRange(DecidedShipment.To, FinalDestination, toMove))
            {
                var move = ConstructMove(FinalDestination, DecidedShipment.To, toMove);
                if (move != null) return move;
            }
        }

        //Move the biggest battalion threatened by ally presence
        var battalionThreatenedByAllyPresence = BattalionThatShouldBeMovedDueToAllyPresence;
        if (battalionThreatenedByAllyPresence != null)
        {
            var moveTo = DetermineMostSuitableNearbyLocation(battalionThreatenedByAllyPresence, true, true);
            if (moveTo != null)
            {
                LogInfo("Move biggest battalion threatened by ally presence");
                var move = ConstructMove(moveTo, battalionThreatenedByAllyPresence.Location, battalionThreatenedByAllyPresence.Battalion);
                if (move != null) return move;
            }
        }

        //Move the biggest battalion threatened by storm
        if (!LastTurn && !winning)
        {
            var biggestBattalionThreatenedByStorm = BiggestBattalionThreatenedByStormWithoutSpice;
            if (biggestBattalionThreatenedByStorm != null)
            {
                var moveTo = DetermineMostSuitableNearbyLocation(biggestBattalionThreatenedByStorm, true, false);
                if (moveTo != null)
                {
                    LogInfo("Move biggest battalion threatened by storm");
                    var move = ConstructMove(moveTo, biggestBattalionThreatenedByStorm.Location, biggestBattalionThreatenedByStorm.Battalion);
                    if (move != null) return move;
                }
            }
        }

        //Move from spiceless non-stronghold location (if not needed for atomics) to safe stronghold or spice or rock
        var biggestBattalionInSpicelessNonStronghold = BiggestBattalionInSpicelessNonStrongholdLocationOnRock;
        if (biggestBattalionInSpicelessNonStronghold != null)
        {
            var moveTo = DetermineMostSuitableNearbyLocation(biggestBattalionInSpicelessNonStronghold, false, false);
            if (moveTo != null)
            {
                LogInfo("Move from spiceless non-stronghold location (if not needed for atomics) to safe stronghold or spice or rock");
                var move = ConstructMove(moveTo, biggestBattalionInSpicelessNonStronghold.Location, biggestBattalionInSpicelessNonStronghold.Battalion);
                if (move != null) return move;
            }
        }

        //Move from useless location (if not needed for atomics) to safe stronghold or spice or rock
        var biggestBattalionInSpicelessNonStrongholdNotNearStronghold = BiggestBattalionInSpicelessNonStrongholdLocationInSandOrNotNearStronghold;
        if (biggestBattalionInSpicelessNonStrongholdNotNearStronghold != null)
        {
            var moveTo = DetermineMostSuitableNearbyLocation(biggestBattalionInSpicelessNonStrongholdNotNearStronghold, true, false);
            if (moveTo != null)
            {
                LogInfo("Move from useless non-stronghold location (if not needed for atomics) to safe stronghold or spice or rock");
                var move = ConstructMove(moveTo, biggestBattalionInSpicelessNonStrongholdNotNearStronghold.Location, biggestBattalionInSpicelessNonStrongholdNotNearStronghold.Battalion);
                if (move != null) return move;
            }
        }

        if (Faction == Faction.Blue)
        {
            //Move a stack of advisors from a stronghold to a nearby vacant stronghold
            var biggestStackOfAdvisorsInStrongholdNearVacantStronghold = BiggestMovableStackOfAdvisorsInStrongholdNearVacantStronghold;
            if (biggestStackOfAdvisorsInStrongholdNearVacantStronghold != null)
            {
                var moveTo = VacantAndSafeNearbyStronghold(biggestStackOfAdvisorsInStrongholdNearVacantStronghold.Location, biggestStackOfAdvisorsInStrongholdNearVacantStronghold.Battalion);
                if (moveTo != null)
                {
                    LogInfo("Move partly from unthreatened stronghold location with enough forces to nearby vacant stronghold");
                    var move = ConstructMove(moveTo, biggestStackOfAdvisorsInStrongholdNearVacantStronghold.Location, biggestStackOfAdvisorsInStrongholdNearVacantStronghold.Battalion);
                    if (move != null) return move;
                }
            }
        }

        if (!includeLowPriorityMoves) return null;

        //Move partly from unthreatened stronghold location with enough forces to nearby vacant stronghold
        if (!winning)
        {
            var bigUnthreatenedBattalionNearVacantStronghold = BiggestLargeUnthreatenedMovableBattalionInStrongholdNearVacantStronghold;
            if (bigUnthreatenedBattalionNearVacantStronghold != null)
            {
                var moveTo = VacantAndSafeNearbyStronghold(bigUnthreatenedBattalionNearVacantStronghold.Location, bigUnthreatenedBattalionNearVacantStronghold.Battalion);
                if (moveTo != null)
                {
                    LogInfo("Move partly from unthreatened stronghold location with enough forces to nearby vacant stronghold");
                    var move = ConstructMove(moveTo, bigUnthreatenedBattalionNearVacantStronghold.Location, bigUnthreatenedBattalionNearVacantStronghold.Battalion.TakeHalf());
                    if (move != null) return move;
                }
            }
        }

        //Move partly from unthreatened stronghold location with enough forces to nearby spice
        if (!LastTurn && !winning)
        {
            var bigUnthreatenedBattalionNearSpice = BiggestLargeUnthreatenedMovableBattalionInStrongholdNearSpice;
            if (bigUnthreatenedBattalionNearSpice != null)
            {
                var moveTo = BestSafeAndNearbyResources(bigUnthreatenedBattalionNearSpice.Location,
                                 bigUnthreatenedBattalionNearSpice.Battalion)
                             ?? BestSafeAndNearbyResources(bigUnthreatenedBattalionNearSpice.Location,
                                 bigUnthreatenedBattalionNearSpice.Battalion, true);

                if (moveTo != null)
                {
                    LogInfo("Move partly from unthreatened stronghold location with enough forces to nearby spice");
                    var forcesForCollection = Math.Max(2, Math.Min(DetermineForcesNeededForCollection(moveTo), bigUnthreatenedBattalionNearSpice.Battalion.TotalAmountOfForces / 2));
                    var move = ConstructMove(moveTo, bigUnthreatenedBattalionNearSpice.Location, bigUnthreatenedBattalionNearSpice.Battalion.Take(forcesForCollection, Faction == Faction.Grey));
                    if (move != null) return move;
                }
            }
        }

        //Move towards shield wall to detonate family atomics if needed
        if (!LastTurn && !winning)
            //var locationsNearShieldWall = Map.FindNeighbours(Game.Map.ShieldWall.MiddleLocation, 1, false, Faction, Game.SectorInStorm, null);
            if (!LastTurn && Game.SectorInStorm is >= 0 and <= 8 && Player.TreacheryCards.Any(c => c.Type == TreacheryCardType.Metheor) && !MetheorPlayed.HasForcesAtOrNearShieldWall(Game, Player))
            {
                var troopThatWillBlowShieldWall = DetermineBattalionThatWillDestroyShieldWall(out var from, out var to);
                if (troopThatWillBlowShieldWall != null && to != null)
                {
                    LogInfo("Move towards shield wall to detonate family atomics if needed");
                    var move = ConstructMove(to, from, troopThatWillBlowShieldWall);
                    if (move != null) return move;
                }
            }

        LogInfo("I'm deciding not to move");
        DecidedShipmentAction = ShipmentDecision.None;
        return null;
    }

    protected virtual  MovedBattalion? ConstructMove(Location to, Location from, Battalion battalion)
    {
        if (!AllyDoesntBlock(to.Territory))
            return null;

        if (Faction == Faction.White && Game.HasLowThreshold(Faction.White) && battalion.AmountOfSpecialForces != 0)
            return null;

        var asAdvisors = Faction == Faction.Blue && (Player.SpecialForcesIn(to.Territory) > 0 ||
            (Game.Applicable(Rule.SE_BlueAdvisors) && (battalion.AmountOfSpecialForces > 0 ||
             Game.ContainsConflictingAlly(Player, to))));

        // Caravan validation consists of exactly the placement rules that Move also applies.
        var candidate = new Caravan(Game, Faction)
        {
            Passed = false,
            To = to,
            ForceLocations = new Dictionary<Location, Battalion> { { from, battalion } },
            AsAdvisors = asAdvisors
        };
        if (!candidate.IsValid)
            return null;

        return new MovedBattalion { To = to, From = from, Battalion = battalion, AsAdvisors = asAdvisors };
    }


    public class MovedBattalion
    {
        public required Location From;
        public required Location To;
        public required Battalion Battalion;
        public bool AsAdvisors;
    }

    protected virtual Battalion? DetermineBattalionThatWillDestroyShieldWall(out Location from, out Location? to)
    {
        from = Game.Map.PolarSink;
        to = Game.SectorInStorm != 8 ? Game.Map.FalseWallEast.Locations.First(l => l.Sector == 8) : Game.Map.FalseWallEast.Locations.First(l => l.Sector == 7);
        var result = FindOneTroopThatCanSafelyMove(from, to);

        if (result == null)
        {
            from = Game.Map.TueksSietch;
            to = Game.Map.PastyMesa.Locations.First(l => l.Sector == 7);
            result = FindOneTroopThatCanSafelyMove(from, to);
        }

        if (result == null)
        {
            from = Game.Map.Arrakeen;
            to = Game.SectorInStorm != 8 ? Game.Map.FalseWallEast.Locations.First(l => l.Sector == 8) : Game.Map.FalseWallEast.Locations.First(l => l.Sector == 7);
            result = FindOneTroopThatCanSafelyMove(from, to);
        }

        if (result == null)
        {
            from = Game.Map.Carthag;
            to = Game.SectorInStorm != 8 ? Game.Map.FalseWallEast.Locations.First(l => l.Sector == 8) : Game.Map.FalseWallEast.Locations.First(l => l.Sector == 7);
            result = FindOneTroopThatCanSafelyMove(from, to);
        }

        return result;
    }

    protected virtual FlightUsed? DetermineFlightUsed()
    {
        LogInfo("DetermineFlightUsed()");

        if (ForcesOnPlanet.Count(kvp => !kvp.Key.IsStronghold) > 1 && ForcesOnPlanet.Where(kvp => !kvp.Key.IsStronghold).Sum(lwf => lwf.Value.TotalAmountOfForces) > 3)
            return new FlightUsed(Game, Faction) { MoveThreeTerritories = false };
        
        return null;
    }

    protected virtual FlightDiscoveryUsed? DetermineFlightDiscoveryUsed()
    {
        LogInfo("DetermineFlightDiscoveryUsed()");

        if (!Game.HasOrnithopters(Player) && (
                BiggestBattalionInSpicelessNonStrongholdLocationInSandOrNotNearStronghold != null ||
                BiggestBattalionInSpicelessNonStrongholdLocationNotNearStrongholdAndSpice != null ||
                BiggestBattalionThreatenedByStormWithoutSpice != null ||
                BiggestBattalionInSpicelessNonStrongholdLocationOnRock != null
            ))
            return new FlightDiscoveryUsed(Game, Faction);
        
        return null;
    }

    protected virtual Location? DetermineMostSuitableNearbyLocation(BattalionInLocation battalionAtLocation, bool includeSecondBestLocations, bool mustMove)
    {
        return DetermineMostSuitableNearbyLocation(battalionAtLocation.Location, battalionAtLocation.Battalion, includeSecondBestLocations, mustMove);
    }

    protected virtual T Log<T>(string message, T returnValue)
    {
        LogInfo($"{message}: {returnValue}");
        return returnValue;
    }

    protected virtual Location? DetermineMostSuitableNearbyLocation(Location location, Battalion battalion, bool includeSecondBestLocations, bool mustMove)
    {
        var result = NearbyStrongholdOfWinningOpponent(location, battalion, false);
        if (result != null) return Log("Suitable NearbyStrongholdOfWinningOpponent excluding bots", result);
        
        result = NearbyStrongholdOfWinningOpponent(location, battalion, true);
        if (result != null) return Log("Suitable NearbyStrongholdOfWinningOpponent including bots", result);

        result = VacantAndSafeNearbyStronghold(location, battalion);
        if (result != null) return Log("Suitable VacantAndSafeNearbyStronghold", result);

        result = NearbyStrongholdOfAlmostWinningOpponent(location, battalion, false);
        if (result != null) return Log("Suitable NearbyStrongholdOfAlmostWinningOpponent excluding bots", result);
        
        result = NearbyStrongholdOfAlmostWinningOpponent(location, battalion, true);
        if (result != null) return Log("Suitable NearbyStrongholdOfAlmostWinningOpponent including bots", result);

        result = WeakAndSafeNearbyStronghold(location, battalion);
        if (result != null) return Log("Suitable WeakAndSafeNearbyStronghold", result);

        if (!LastTurn)
        {
            result = BestSafeAndNearbyResources(location, battalion);
            if (result != null) return Log("Suitable BestSafeAndNearbyResources without fighting", result);
        }
        
        result = UnthreatenedAndSafeNearbyStronghold(location, battalion);
        if (result != null) return Log("Suitable UnthreatenedAndSafeNearbyStronghold", result);

        result = WinnableNearbyStronghold(location, battalion);
        if (result != null) return Log("Suitable WinnableNearbyStronghold", result);

        if (!LastTurn)
        {
            result = BestSafeAndNearbyDiscovery(location, battalion);
            if (result != null) return Log("Nearby Discovery", result);
            
            result = BestSafeAndNearbyResources(location, battalion, true);
            if (result != null) return Log("Suitable BestSafeAndNearbyResources with fighting", result);
        }

        if (includeSecondBestLocations)
        {
            if (!LastTurn && WithinRange(location, Game.Map.PolarSink, battalion))
            {
                result = Game.Map.PolarSink;
                return Log("Suitable - Polar Sink nearby?", result);
            }

            if (!Equals(location, Game.Map.PolarSink))
            {
                result = Game.Map.Locations(false).FirstOrDefault(l => Game.IsProtectedFromStorm(l) && WithinRange(location, l, battalion) && NotOccupiedByOthers(l.Territory) && l.Territory != location.Territory);
                if (result != null) return Log("Suitable nearby Rock", result);
            }
        }

        if (!mustMove) return null;
        
        result = PlacementEvent.ValidTargets(Game, Player, location, battalion).FirstOrDefault(l => AllyDoesntBlock(l.Territory) && !Equals(l, location));
        LogInfo("Suitable - any location without my ally: {0}", result);

        return result;
    }
}