/*
 * Copyright (C) 2020-2025 Ronald Ossendrijver (admin@treachery.online)
 * This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. This
 * program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details. You should have
 * received a copy of the GNU General Public License along with this program. If not, see <http://www.gnu.org/licenses/>.
 */

 using System.Collections.Concurrent;

 namespace Treachery.Bots;

public partial class BasicBot(Game game, Player player, BotParameters param) : IBot
{
    protected const bool LogBotInfo = false;
    protected readonly ConcurrentQueue<InvalidBotDecision> _invalidDecisions = new();

    public static bool LogErrorsToConsole { get; set; } = true;

    public static bool CaptureGameStateOnInvalidDecision { get; set; } = true;

    public event Action<string>? ErrorReported;

    public int ExceptionCount { get; protected set; }
    
    protected virtual Game Game { get; set; } = game;

    protected virtual Player Player { get; set; } = player;
    
    protected virtual BotParameters Param { get; } = param;

    protected virtual Faction Faction => Player.Faction;

    protected virtual Faction Ally => Player.Ally;

    protected virtual Player? AlliedPlayer => Player.AlliedPlayer;

    protected virtual int Resources => Player.Resources;
    
    #region PublicInterface
    
    public void SetGameAndPlayer(Game game, Player player)
    {
        Game = game;
        Player = player;
    }

    public virtual GameEvent? DetermineHighestPriorityInPhaseAction(List<Type> events)
    {
        GameEvent? action = null;

        if (Do(DetermineNexusPlayed, ref action, events) ||
            Do(DetermineDealCancelled, ref action, events) ||
            Do(DetermineAcceptOrCancelPurpleRevival, ref action, events) ||
            Do(DetermineThoughtAnswered, ref action, events) ||
            Do(DetermineThought, ref action, events)) return action;

        return null;
    }

    public virtual GameEvent? DetermineHighPriorityInPhaseAction(List<Type> events)
    {
        GameEvent? action = null;

        if (Do(DetermineVoice, ref action, events)) return action;

        return null;
    }

    public virtual GameEvent? DetermineMiddlePriorityInPhaseAction(List<Type> events)
    {
        GameEvent? action = null;

        if (Do(DetermineMetheorPlayed, ref action, events) ||
            Do(DetermineAmalPlayed, ref action, events) ||
            Do(DetermineRecruitsPlayed, ref action, events) ||
            Do(DetermineSetIncreasedRevivalLimits, ref action, events) ||
            Do(DetermineSetShipmentPermission, ref action, events) ||
            Do(DetermineDealAccepted, ref action, events) ||
            Do(DetermineRequestPurpleRevival, ref action, events) ||
            Do(DetermineDistransUsed, ref action, events) ||
            Do(DetermineJuicePlayed, ref action, events) ||
            Do(DeterminePortableAntidoteUsed, ref action, events) ||
            Do(DetermineDiplomacy, ref action, events) ||
            Do(DetermineSwitchedSkilledLeader, ref action, events) ||
            Do(DetermineRetreat, ref action, events) ||
            Do(DetermineHmsAdvantageChosen, ref action, events) ||
            Do(DeterminePlanetology, ref action, events) ||
            Do(DeterminePrescience, ref action, events) ||
            Do(DetermineCardGiven, ref action, events) ||
            Do(DetermineKarmaShipmentPrevention, ref action, events)) return action;

        return null;
    }

    public virtual GameEvent? DetermineLowPriorityInPhaseAction(List<Type> events)
    {
        GameEvent? action = null;

        if (Do(DetermineDealOffered, ref action, events) ||
            Do(DetermineFactionTradeOffered, ref action, events) ||
            Do(DetermineSkillAssigned, ref action, events) ||
            Do(DetermineStormDialled, ref action, events) ||
            Do(DetermineClairvoyanceAnswered, ref action, events) ||
            Do(DetermineTraitorsSelected, ref action, events) ||
            Do(DetermineStormSpellPlayed, ref action, events) ||
            Do(DetermineTestingStationUsed, ref action, events) ||
            Do(DetermineThumperPlayed, ref action, events) ||
            Do(DetermineHarvesterPlayed, ref action, events) ||
            Do(DetermineAllianceBroken, ref action, events) ||
            Do(DetermineAllianceOffered, ref action, events) ||
            Do(DetermineAlliancePermissions, ref action, events) ||
            Do(DetermineCharityClaimed, ref action, events) ||
            Do(DetermineBlackMarketBid, ref action, events) ||
            Do(DetermineBid, ref action, events) ||
            Do(DetermineRevival, ref action, events) ||
            Do(DetermineDelay, ref action, events) ||
            Do(DetermineRaiseDeadPlayed, ref action, events) ||
            Do(DetermineShipment, ref action, events) ||
            Do(DetermineCaravan, ref action, events) ||
            Do(DetermineMove, ref action, events) ||
            Do(DetermineBattleInitiated, ref action, events) ||
            Do(DetermineClairvoyance, ref action, events) ||
            Do(DetermineBattle, ref action, events) ||
            Do(DeterminePoisonToothCancelled, ref action, events) ||
            Do(DetermineTreacheryCalled, ref action, events) ||
            Do(DetermineBattleConcluded, ref action, events) ||
            Do(DetermineMulliganPerformed, ref action, events) ||
            Do(DetermineReplacedCardWon, ref action, events) ||
            Do(DetermineVendettaStarted, ref action, events) ||
            Do(DetermineVendettaCardReturned, ref action, events) ||
            Do(DetermineAudited, ref action, events) ||
            Do(DetermineAuditCancelled, ref action, events) ||
            Do(DetermineCardTraded, ref action, events) ||
            Do(DetermineRockWasMelted, ref action, events) ||
            Do(DetermineResidualPlayed, ref action, events) ||
            Do(DetermineFlightUsed, ref action, events) ||
            Do(DetermineFlightDiscoveryUsed, ref action, events) ||
            Do(DetermineDiscardedSearchedAnnounced, ref action, events) ||
            Do(DetermineDiscardedSearched, ref action, events) ||
            Do(DetermineDiscardedTaken, ref action, events) ||
            Do(DetermineBureaucracy, ref action, events) ||
            Do(DetermineNexusCardDrawn, ref action, events) ||
            Do(DetermineExtortionPrevented, ref action, events) ||
            Do(DetermineDiscarded, ref action, events) ||
            Do(DetermineTraitorDiscarded, ref action, events) ||
            Do(DetermineAllianceByTerror, ref action, events) ||
            Do(DetermineAllianceByAmbassador, ref action, events) ||
            Do(DetermineLoserConcluded, ref action, events) ||
            Do(DetermineDivideResources, ref action, events) ||
            Do(DetermineDivideResourcesAccepted, ref action, events) ||
            Do(DetermineBattleClaimed, ref action, events) ||
            Do(DetermineNexusVoted, ref action, events) ||
            Do(DetermineDiscoveryRevealed, ref action, events) ||
            Do(DetermineDiscoveryEntered, ref action, events) ||
            Do(DetermineResourcesTransferred, ref action, events) ||

            //Brown
            Do(DetermineBrownEconomics, ref action, events) ||
            Do(DetermineBrownRemoveForce, ref action, events) ||
            Do(DetermineResourcesAudited, ref action, events) ||

            //Black
            Do(DetermineCaptured, ref action, events) ||
            Do(DetermineKarmaHandSwapInitiated, ref action, events) ||
            Do(DetermineKarmaHandSwap, ref action, events) ||

            //Blue
            Do(DetermineBlueAccompanies, ref action, events) ||
            Do(DetermineBluePrediction, ref action, events) ||
            Do(DetermineBlueFlip, ref action, events) ||
            Do(DetermineBlueBattleAnnouncement, ref action, events) ||
            Do(DetermineBluePlacement, ref action, events) ||
            Do(DetermineHarkonnenTraitorsRedrawn, ref action, events) ||
            Do(DetermineLittleMakerPlaced, ref action, events) ||
            Do(DetermineAllyRidesMonster, ref action, events) ||
            Do(DetermineKaramaResponseKarma, ref action, events) ||
            Do(DetermineKaramaResponsePassed, ref action, events) ||

            //Yellow
            Do(DetermineYellowRidesMonster, ref action, events) ||
            Do(DetermineYellowSentMonster, ref action, events) ||
            Do(DeterminePerformYellowSetup, ref action, events) ||
            Do(DetermineTakeLosses, ref action, events) ||

            //Grey
            Do(DetermineGreyRemovedCardFromAuction, ref action, events) ||
            Do(DetermineGreySelectedStartingCard, ref action, events) ||
            Do(DetermineGreySwappedCardOnBid, ref action, events) ||
            Do(DeterminePerformHmsPlacement, ref action, events) ||
            Do(DeterminePerformHmsMovement, ref action, events) ||

            //Red
            Do(DetermineKarmaFreeRevival, ref action, events) ||
            Do(DetermineRedDiscarded, ref action, events) ||

            //Cyan
            Do(DetermineTerrorPlanted, ref action, events) ||
            Do(DetermineTerrorRevealed, ref action, events) ||
            Do(DeterminePerformCyanSetup, ref action, events) ||

            //Pink
            Do(DetermineEcazInitialPlacement, ref action, events) ||
            Do(DetermineAmbassadorPlaced, ref action, events) ||
            Do(DetermineAmbassadorActivated, ref action, events) ||

            //Purple
            Do(DetermineFaceDancerRevealed, ref action, events) ||
            Do(DetermineFaceDanced, ref action, events) ||
            Do(DetermineFaceDancerReplaced, ref action, events) ||

            //White
            Do(DetermineWhiteAnnouncesBlackMarket, ref action, events) ||
            Do(DetermineWhiteAnnouncesAuction, ref action, events) ||
            Do(DetermineWhiteSpecifiesAuction, ref action, events) ||
            Do(DetermineWhiteKeepsUnsoldCard, ref action, events) ||
            Do(DetermineWhiteRevealedNoField, ref action, events)) return action;

        return null;
    }


    public virtual GameEvent? DetermineEndPhaseAction(List<Type> events)
    {
        GameEvent? action = null;

        if (Do(DetermineEndPhase, ref action, events)) return action;


        return null;
    }

    protected virtual EndPhase DetermineEndPhase()
    {
        return new EndPhase(Game, Faction);
    }

    protected virtual bool Do<T>(Func<T> method, ref GameEvent? action, IEnumerable<Type> allowedActions) where T : GameEvent?
    {
        if (typeof(T) == typeof(GameEvent)) throw new ArgumentException("Illegally typed method: " + method);

        if (action == null && allowedActions.Contains(typeof(T)))
        {
            try
            {
                action = method();
            }
            catch (Exception e)
            {
                ExceptionCount++;
                ReportError("--error occured -->" + e);
            }

            if (action != null)
            {
                var error = action.Validate();
                if (error != null)
                {
                    ReportError($"--invalid decision ({action.GetType()})--> {action.GetMessage()}: {error}");
                    _invalidDecisions.Enqueue(new InvalidBotDecision(
                        DateTime.UtcNow,
                        Faction,
                        Player.Seat,
                        action.GetType().Name,
                        action.GetMessage()?.ToString() ?? string.Empty,
                        error.ToString(),
                        CaptureGameStateOnInvalidDecision ? GameState.GetStateAsString(Game) : string.Empty));
                }
                else
                {
                    LogInfo($"--valid decision ({action.GetType()})--> {action.GetMessage()}");
                    return true;
                }
            }
        }

        return false;
    }

    public IReadOnlyList<InvalidBotDecision> DrainInvalidDecisions()
    {
        var decisions = new List<InvalidBotDecision>();
        while (_invalidDecisions.TryDequeue(out var decision))
            decisions.Add(decision);

        return decisions;
    }

    #endregion PublicInterface

    #region SupportMethods

    protected static void LogInfo(string msg, params object?[] pars)
    {
        #pragma warning disable CS0162 // Unreachable code detected
        // ReSharper disable HeuristicUnreachableCode
        
        if (!LogBotInfo) return;
        
        if (Message.DefaultDescriber != null)
            Console.WriteLine(Message.DefaultDescriber.Format(msg, pars));
        else
            Console.WriteLine(msg, pars);
        
        // ReSharper restore HeuristicUnreachableCode
        #pragma warning restore CS0162 // Unreachable code detected
    }

    protected static void LogInfo(Message? message)
    {
        #pragma warning disable CS0162 // Unreachable code detected
        // ReSharper disable HeuristicUnreachableCode
        
        if (!LogBotInfo) return;
        
        if (message == null) return;
        
        if (Message.DefaultDescriber != null)
            Console.WriteLine(message.ToString(Message.DefaultDescriber));
        else
            Console.WriteLine(message);
        
        // ReSharper restore HeuristicUnreachableCode
        #pragma warning restore CS0162 // Unreachable code detected
    }
    
    private void ReportError(string msg, params object?[] pars)
    {
        if (ErrorReported != null)
        {
            var text = pars.Length == 0
                ? msg
                : Message.DefaultDescriber?.Format(msg, pars) ?? string.Format(msg, pars);
            ErrorReported(text);
        }

        LogError(msg, pars);
    }

    protected static void LogError(string msg, params object?[] pars)
    {
        if (LogErrorsToConsole)
        {
            if (Message.DefaultDescriber != null)
                Console.WriteLine(Message.DefaultDescriber.Format(msg, pars));
            else
                Console.WriteLine(msg, pars);
        }
    }

    protected readonly LoggedRandom _random = new();

    protected virtual int D(int amount, int sides)
    {
        if (amount == 0 || sides == 0) return 0;

        var result = 0;
        for (var i = 0; i < amount; i++) result += _random.Next(sides) + 1;
        return result;
    }

    #endregion SupportMethods
}

public sealed record InvalidBotDecision(
    DateTime OccurredAt,
    Faction Faction,
    int Seat,
    string ActionType,
    string Message,
    string ValidationError,
    string GameState);