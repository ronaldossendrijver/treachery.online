using System.Reflection;

namespace Treachery.Test;

[TestClass]
public class SecondEditionCardTests
{
    [TestMethod]
    [DataRow(Faction.Green, MainPhase.Battle, Phase.BattlePhase, typeof(KarmaPrescience))]
    [DataRow(Faction.Yellow, MainPhase.Blow, Phase.BlowReport, typeof(KarmaMonster))]
    [DataRow(Faction.Red, MainPhase.Resurrection, Phase.ResurrectionReport, typeof(KarmaFreeRevival))]
    [DataRow(Faction.Orange, MainPhase.ShipmentAndMove, Phase.ShipmentAndMoveConcluded, typeof(KarmaShipmentPrevention))]
    public void FactionKaramaPowersAreAvailableInTheSecondEditionPreset(Faction faction, MainPhase mainPhase, Phase phase, Type power)
    {
        var game = CreateGame(faction, Faction.Black);
        game.Rules.Clear();
        game.Rules.AddRange(Game.RulesetDefinition[Ruleset.SecondEdition]);
        Set(game, nameof(Game.CurrentMainPhase), mainPhase);
        Set(game, nameof(Game.CurrentPhase), phase);
        Set(game, nameof(Game.CurrentTurn), 2);
        if (faction == Faction.Green)
            Set(game, nameof(Game.CurrentBattle), new BattleInitiated(game, faction) { Target = Faction.Black });
        var player = game.GetPlayer(faction)!;

        Assert.DoesNotContain(power, game.GetApplicableEvents(player, false));
        player.TreacheryCards.Add(TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Karma));
        Assert.Contains(power, game.GetApplicableEvents(player, false));

        game.Rules.Remove(Rule.SE_Karama);
        Assert.DoesNotContain(power, game.GetApplicableEvents(player, false));
    }

    [TestMethod]
    public void BlessTheMakerSpendsTheSelectedPowerCardAndOpensTheNexus()
    {
        var game = CreateGame(Faction.Yellow, Faction.Black);
        game.Rules.AddRange([Rule.SE_FremenWorms, Rule.SpiritWorldKarama]);
        Set(game, nameof(Game.CurrentMainPhase), MainPhase.Blow);
        Set(game, nameof(Game.CurrentPhase), Phase.BlowReport);
        Set(game, nameof(Game.CurrentTurn), 2);
        var fremen = game.GetPlayer(Faction.Yellow)!;
        var karama = TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Karma);
        var caravan = TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Caravan);
        fremen.TreacheryCards.AddRange([karama, caravan]);
        var power = new KarmaMonster(game, Faction.Yellow) { PowerCardId = TreacheryCardManager.Lookup.GetId(caravan) };

        Assert.IsNull(power.Execute(true, false));
        Assert.Contains(karama, fremen.TreacheryCards);
        Assert.DoesNotContain(caravan, fremen.TreacheryCards);
        Assert.AreEqual(Phase.AllianceA, game.CurrentPhase);
    }

    [TestMethod]
    public void VoiceTargetsCategoriesAndCannotCommandWorthlessOrCheapHeroes()
    {
        var game = CreateGame(Faction.Blue, Faction.Red);
        game.Rules.Add(Rule.SE_VoiceByCategory);
        var types = Voice.ValidTypes(game).ToArray();
        Assert.IsFalse(types.Contains(TreacheryCardType.Useless));
        Assert.IsFalse(types.Contains(TreacheryCardType.Mercenary));
        Assert.IsTrue(Voice.IsVoicedBy(game, true, true, TreacheryCardType.Laser, TreacheryCardType.Weapon));
        Assert.IsFalse(Voice.IsVoicedBy(game, true, true, TreacheryCardType.PoisonTooth, TreacheryCardType.Poison));
        Assert.IsTrue(Voice.IsVoicedBy(game, false, true, TreacheryCardType.ShieldAndAntidote, TreacheryCardType.Defense));
        Assert.IsTrue(Voice.IsVoicedBy(game, false, true, TreacheryCardType.ShieldAndAntidote, TreacheryCardType.ProjectileDefense));
        Assert.IsFalse(Voice.IsVoicedBy(game, false, true, TreacheryCardType.WeirdingWay, TreacheryCardType.ProjectileDefense));
        Assert.IsTrue(Voice.IsVoicedBy(game, false, false, TreacheryCardType.WeirdingWay, TreacheryCardType.ProjectileDefense));
    }
    [TestMethod]
    public void SpiritWorldAddsAnAlternativeWithoutReplacingKarama()
    {
        var game = CreateGame(Faction.Green, Faction.Red);
        game.Rules.Add(Rule.SpiritWorldKarama);
        var green = game.GetPlayer(Faction.Green)!;
        var karama = TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Karma);
        var atomics = TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Metheor);
        green.TreacheryCards.AddRange([karama, atomics]);
        CollectionAssert.AreEquivalent(new[] { karama, atomics }, Karma.ValidPowerCards(game, green).ToArray());
        Assert.IsFalse(Karma.ValidKarmaCards(game, green).Contains(atomics));
    }

    [TestMethod]
    public void BeneGesseritWorthlessCardsSupportEitherEffectButSolarisCannotCancel()
    {
        var game = CreateGame(Faction.Blue, Faction.Red);
        game.Rules.Add(Rule.BlueWorthlessAsKarma);
        var blue = game.GetPlayer(Faction.Blue)!;
        var worthless = TreacheryCardManager.Items.First(c => c.IsUseless);
        var solaris = TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Solaris);
        blue.TreacheryCards.AddRange([worthless, solaris]);
        Assert.IsTrue(Karma.ValidKarmaCards(game, blue).Contains(worthless));
        Assert.IsTrue(Karma.ValidSolarisCards(game, blue).Contains(worthless));
        Assert.IsFalse(Karma.ValidKarmaCards(game, blue).Contains(solaris));
    }

    [TestMethod]
    public void SolarisCanBuyAnAuctionCardOrDiscountAReserveShipmentButCannotRemoveBidLimits()
    {
        var game = CreateGame(Faction.Green, Faction.Red);
        game.Rules.Add(Rule.SE_Solaris);
        Set(game, nameof(Game.CurrentAuctionType), AuctionType.Normal);
        var green = game.GetPlayer(Faction.Green)!;
        var solaris = TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Solaris);
        green.TreacheryCards.Add(solaris);

        Assert.IsTrue(Bid.ValidKarmaCards(game, green).Contains(solaris));
        Assert.IsNull(new Bid(game, Faction.Green) { KarmaBid = true, KarmaCard = solaris }.Validate());
        Assert.IsNotNull(new Bid(game, Faction.Green) { KarmaBid = true }.Validate());
        Assert.IsNotNull(new Bid(game, Faction.Green) { Amount = 101, KarmaCard = solaris }.Validate());
        Assert.IsTrue(Shipment.ValidKarmaCards(game, green).Contains(solaris));

        var shipment = new Shipment(game, Faction.Green)
        {
            To = game.Map.Arrakeen,
            ForceAmount = 1,
            KarmaCard = solaris
        };
        Assert.AreEqual(1, Shipment.DetermineCost(game, green, shipment));
    }

    [TestMethod]
    public void PrescienceWaitsForKaramaResponsesBeforePrivateInformationIsVisible()
    {
        var game = CreateGame(Faction.Green, Faction.Red);
        var karama = TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Karma);
        game.GetPlayer(Faction.Red)!.TreacheryCards.Add(karama);
        Set(game, nameof(Game.CurrentPhase), Phase.BattlePhase);
        Set(game, nameof(Game.CurrentPrescience), new Prescience(game, Faction.Green) { Aspect = PrescienceAspect.Weapon });
        Invoke(game, "BeginSecondEditionKaramaResponse", FactionAdvantage.GreenBattlePlanPrescience, Faction.Green);
        Assert.AreEqual(Phase.KaramaResponse, game.CurrentPhase);
        Assert.IsFalse(game.MaySeeBattlePrescience(Faction.Green));
        var cancellation = new Karma(game, Faction.Red) { Card = karama, Prevented = FactionAdvantage.GreenBattlePlanPrescience };
        Assert.IsNull(cancellation.Validate());
        Assert.IsNull(cancellation.Execute(false, true));
        Assert.IsNull(game.CurrentPrescience);
        Assert.AreEqual(Phase.BattlePhase, game.CurrentPhase);
    }

    [TestMethod]
    public void SardaukarCancellationMustPrecedeEitherPlanAndCannotTargetEconomy()
    {
        var game = CreateGame(Faction.Green, Faction.Red);
        Set(game, nameof(Game.CurrentMainPhase), MainPhase.Battle);
        Set(game, nameof(Game.CurrentBattle), new BattleInitiated(game, Faction.Green) { Target = Faction.Red });
        var green = game.GetPlayer(Faction.Green)!;
        Assert.IsTrue(Karma.ValidFactionAdvantages(game, green).Contains(FactionAdvantage.RedSpecialForceBonus));
        Assert.IsFalse(Karma.ValidFactionAdvantages(game, green).Contains(FactionAdvantage.RedReceiveBid));
        Set(game, nameof(Game.DefenderPlan), new Battle(game, Faction.Red));
        Assert.IsFalse(Karma.ValidFactionAdvantages(game, green).Contains(FactionAdvantage.RedSpecialForceBonus));
    }

    [TestMethod]
    public void VendettaSkipsEmptyPlayersInBothDirections()
    {
        var game = CreateGame(Faction.Black, Faction.Green, Faction.Red);
        game.Rules.Add(Rule.SE_HarkonnenVendetta);
        var black = game.GetPlayer(Faction.Black)!;
        var green = game.GetPlayer(Faction.Green)!;
        var karama = TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Karma);
        var weapon = TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Projectile);
        var defense = TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Shield);
        black.TreacheryCards.Add(karama);
        green.TreacheryCards.Add(weapon);
        Set(game, nameof(Game.TreacheryDeck), new Deck<TreacheryCard>([defense], new LoggedRandom()));
        Set(game, nameof(Game.CurrentPhase), Phase.BiddingReport);
        var vendetta = new VendettaStarted(game, Faction.Black);
        Assert.IsNull(vendetta.Validate());
        Assert.IsNull(vendetta.Execute(false, true));
        CollectionAssert.AreEqual(new[] { Faction.Green }, game.VendettaRecipients.ToArray());
        Assert.IsNull(new VendettaCardReturned(game, Faction.Black) { CardId = TreacheryCardManager.Lookup.GetId(defense) }.Execute(false, true));
        Assert.AreEqual(0, game.GetPlayer(Faction.Red)!.TreacheryCards.Count);
        Assert.AreEqual(1, green.TreacheryCards.Count);
        Assert.AreEqual(Phase.BiddingReport, game.CurrentPhase);
        Assert.IsTrue(black.SpecialKarmaPowerUsed);
    }

    [TestMethod]
    public void VendettaReshufflesNormalDiscardWhenDeckIsEmpty()
    {
        var game = CreateGame(Faction.Black, Faction.Green);
        game.Rules.Add(Rule.SE_HarkonnenVendetta);
        var black = game.GetPlayer(Faction.Black)!;
        var karama = TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Karma);
        black.TreacheryCards.Add(karama);
        Set(game, nameof(Game.TreacheryDeck), new Deck<TreacheryCard>(new LoggedRandom()));
        Set(game, nameof(Game.CurrentPhase), Phase.BiddingReport);
        Assert.IsNull(new VendettaStarted(game, Faction.Black).Execute(false, true));
        Assert.AreEqual(1, black.TreacheryCards.Count);
        Assert.AreEqual(0, game.VendettaRecipients.Count);
        Assert.AreEqual(Phase.BiddingReport, game.CurrentPhase);
    }

    [TestMethod]
    public void AlliedSecondEditionDealCannotTransferSpice()
    {
        var game = CreateGame(Faction.Green, Faction.Black);
        game.Rules.Add(Rule.SE_Deals);
        game.GetPlayer(Faction.Green)!.Ally = Faction.Black;
        game.GetPlayer(Faction.Black)!.Ally = Faction.Green;
        var offer = new DealOffered(game, Faction.Green)
        {
            To = [Faction.Black],
            Price = 1
        };
        game.DealOffers.Add(offer);

        Assert.IsNotNull(offer.Acceptance(Faction.Black).Validate());
    }

    [TestMethod]
    public void AlliedSecondEditionDealDoesNotCreateBindingCommitment()
    {
        var game = CreateGame(Faction.Green, Faction.Black);
        game.Rules.Add(Rule.SE_Deals);
        game.GetPlayer(Faction.Green)!.Ally = Faction.Black;
        game.GetPlayer(Faction.Black)!.Ally = Faction.Green;
        game.DealOffers.Add(new DealOffered(game, Faction.Green)
        {
            To = [Faction.Black],
            Type = DealType.DontShipOrMoveTo
        });
        var accepted = game.DealOffers[0].Acceptance(Faction.Black);

        typeof(DealAccepted).GetMethod("ExecuteConcreteEvent", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(accepted, null);

        Assert.AreEqual(0, game.Deals.Count);
    }

    [TestMethod]
    public void EmperorCanGiftSpiceToAnAllyOnlyAtPhaseEnd()
    {
        var game = CreateGame(Faction.Red, Faction.Green);
        game.Rules.Add(Rule.SE_EmperorAlliance);
        game.GetPlayer(Faction.Red)!.Ally = Faction.Green;
        game.GetPlayer(Faction.Green)!.Ally = Faction.Red;
        var gift = new Donated(game, Faction.Red) { Target = Faction.Green, Resources = 1 };

        Set(game, nameof(Game.CurrentMoment), MainPhaseMoment.Middle);
        Assert.IsNotNull(gift.Validate());
        Set(game, nameof(Game.CurrentMoment), MainPhaseMoment.End);
        Assert.IsNull(gift.Validate());
    }

    [TestMethod]
    public void MentatPauseRejectsNewDealsAndBribes()
    {
        var game = CreateGame(Faction.Green, Faction.Red);
        game.Rules.Add(Rule.SE_Deals);
        game.Rules.Add(Rule.SE_CardTiming);
        Set(game, nameof(Game.CurrentMainPhase), MainPhase.Contemplate);
        var offer = new DealOffered(game, Faction.Green) { To = [Faction.Red] };
        game.DealOffers.Add(offer);

        Assert.IsNotNull(offer.Validate());
        Assert.IsNotNull(offer.Acceptance(Faction.Red).Validate());
        Assert.IsNotNull(new Donated(game, Faction.Green) { Target = Faction.Red, Resources = 1 }.Validate());
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void BeforeStormCardKeepsTheOtherCardAvailableToTheSameEligibleFaction(bool atomicsFirst)
    {
        var game = CreateStormCardWindow(Faction.Green, Faction.Green);
        var green = game.GetPlayer(Faction.Green)!;

        var atomics = new MetheorPlayed(game, Faction.Green);
        var weather = new StormSpellPlayed(game, Faction.Green) { MoveAmount = 3 };
        GameEvent first = atomicsFirst ? atomics : weather;
        GameEvent second = atomicsFirst ? weather : atomics;

        Assert.IsNull(first.Execute(true, false)?.ToString(DefaultSkin.SecondEdition));
        Assert.AreEqual(Phase.BeforeStormCard, game.CurrentPhase);
        Assert.Contains(second.GetType(), game.GetApplicableEvents(green, false));
        Assert.IsNull(second.Execute(true, false)?.ToString(DefaultSkin.SecondEdition));
        Assert.IsTrue(game.ShieldWallDestroyed);
        Assert.AreEqual(3, game.NextStormMoves);
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void BeforeStormCardLetsALaterFactionRespondWithTheOtherCard(bool atomicsFirst)
    {
        var (earlier, later) = StormOrder(CreateGame(Faction.Green, Faction.Red));
        var game = CreateStormCardWindow(atomicsFirst ? earlier : later, atomicsFirst ? later : earlier);

        GameEvent first = atomicsFirst ? new MetheorPlayed(game, earlier) : new StormSpellPlayed(game, earlier) { MoveAmount = 3 };
        GameEvent second = atomicsFirst ? new StormSpellPlayed(game, later) { MoveAmount = 3 } : new MetheorPlayed(game, later);

        Assert.IsNull(first.Execute(true, false)?.ToString(DefaultSkin.SecondEdition));
        Assert.Contains(second.GetType(), game.GetApplicableEvents(game.GetPlayer(later)!, false));
        Assert.IsNull(second.Execute(true, false)?.ToString(DefaultSkin.SecondEdition));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void BeforeStormCardDoesNotLetAnEarlierFactionRespondAfterALaterOne(bool atomicsFirst)
    {
        var (earlier, later) = StormOrder(CreateGame(Faction.Green, Faction.Red));
        var game = CreateStormCardWindow(atomicsFirst ? later : earlier, atomicsFirst ? earlier : later);

        GameEvent first = atomicsFirst ? new MetheorPlayed(game, later) : new StormSpellPlayed(game, later) { MoveAmount = 3 };
        var secondType = atomicsFirst ? typeof(StormSpellPlayed) : typeof(MetheorPlayed);

        Assert.Contains(secondType, game.GetApplicableEvents(game.GetPlayer(earlier)!, false));
        Assert.IsNull(first.Execute(true, false)?.ToString(DefaultSkin.SecondEdition));
        Assert.DoesNotContain(secondType, game.GetApplicableEvents(game.GetPlayer(earlier)!, false));
    }

    [TestMethod]
    public void AfterTheStormCardIsRevealedOnlyFamilyAtomicsMayStillBePlayed()
    {
        var game = CreateStormCardWindow(Faction.Green, Faction.Green);
        Set(game, nameof(Game.CurrentPhase), Phase.MetheorAndStormSpell);

        var actions = game.GetApplicableEvents(game.GetPlayer(Faction.Green)!, false);

        Assert.Contains(typeof(MetheorPlayed), actions);
        Assert.DoesNotContain(typeof(StormSpellPlayed), actions);
    }

    internal static Game CreateStormCardWindow(Faction atomicsHolder, Faction weatherControlHolder)
    {
        var game = CreateGame(Faction.Green, Faction.Red);
        game.Rules.Clear();
        game.Rules.AddRange(Game.RulesetDefinition[Ruleset.SecondEdition]);
        game.GetPlayer(Faction.Green)!.Seat = 0;
        game.GetPlayer(Faction.Red)!.Seat = 1;
        var atomics = game.GetPlayer(atomicsHolder)!;
        atomics.AddForces(game.Map.ShieldWall.Locations.First(), 1, false);
        atomics.TreacheryCards.Add(TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Metheor));
        game.GetPlayer(weatherControlHolder)!.TreacheryCards.Add(TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.StormSpell));
        Set(game, nameof(Game.CurrentTurn), 2);
        Set(game, nameof(Game.CurrentMainPhase), MainPhase.Storm);
        Set(game, nameof(Game.CurrentPhase), Phase.BeforeStormCard);
        return game;
    }

    private static (Faction Earlier, Faction Later) StormOrder(Game game)
    {
        game.GetPlayer(Faction.Green)!.Seat = 0;
        game.GetPlayer(Faction.Red)!.Seat = 1;
        var first = PlayerSequence.DetermineFirstPlayer(game).Faction;
        return (first, first == Faction.Green ? Faction.Red : Faction.Green);
    }

    [TestMethod]
    public void WarMachineAllowsFourStarsAndOneLeaderOutsideNormalLimits()
    {
        var game = CreateGame(Faction.Red, Faction.Green);
        var red = game.GetPlayer(Faction.Red)!;
        red.SpecialForcesKilled = 4;
        red.TreacheryCards.Add(TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Karma));
        var hero = red.Leaders.First();
        game.LeaderState[hero].DeathCounter = 1;
        game.LeaderRevivalsThisTurn[Faction.Red] = 1;
        game.FactionsThatRevivedSpecialForcesThisTurn.Add(Faction.Red);
        Set(game, nameof(Game.CurrentMainPhase), MainPhase.Resurrection);
        Assert.IsNull(new KarmaFreeRevival(game, Faction.Red) { AmountOfSpecialForces = 4, Hero = hero }.Validate());
        Assert.AreEqual(4, KarmaFreeRevival.ValidMaxAmount(game, red, true));
    }

    [TestMethod]
    public void CheapHeroMayBeWithheldOnlyIfNoActualLeaderIsAvailable()
    {
        var game = CreateGame(Faction.Green, Faction.Red);
        Set(game, nameof(Game.CurrentBattle), new BattleInitiated(game, Faction.Green) { Target = Faction.Red, Territory = game.Map.Arrakeen.Territory });
        var green = game.GetPlayer(Faction.Green)!;
        green.TreacheryCards.Add(TreacheryCardManager.Items.First(c => c.Type == TreacheryCardType.Mercenary));
        Assert.IsNotNull(new Battle(game, Faction.Green) { Hero = null, Weapon = null, Defense = null }.Validate());
        foreach (var leader in green.Leaders) game.LeaderState[leader].DeathCounter = 1;
        Assert.IsNull(new Battle(game, Faction.Green) { Hero = null, Weapon = null, Defense = null }.Validate());
        Assert.IsNotNull(new Battle(game, Faction.Green) { Hero = null, Defense = null, Weapon = TreacheryCardManager.Items.First(c => c.IsWeapon) }.Validate());
    }

    private static Game CreateGame(params Faction[] factions)
    {
        var game = new Game();
        game.Rules.AddRange([Rule.SE_Core, Rule.SE_Karama, Rule.SE_SpiceBonus, Rule.SE_LeaderRevival]);
        var random = new LoggedRandom();
        Set(game, "Random", random);
        Set(game, nameof(Game.TreacheryDiscardPile), new Deck<TreacheryCard>(random));
        foreach (var faction in factions)
        {
            var player = new Player(game, faction) { Resources = 100 };
            player.AssignLeaders(game);
            game.Players.Add(player);
        }
        return game;
    }

    private static void Set(Game game, string name, object value) =>
        typeof(Game).GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.SetValue(game, value);

    private static void Invoke(Game game, string name, params object?[] values) =>
        typeof(Game).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(game, values);
}

[TestClass]
[DoNotParallelize]
public sealed class SecondEditionStormCardPanelTests
{
    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void PlayerPanelKeepsThePlayButtonForTheOtherStormCard(bool atomicsFirst)
    {
        var game = SecondEditionCardTests.CreateStormCardWindow(Faction.Green, Faction.Green);
        var green = game.GetPlayer(Faction.Green)!;
        using var test = new ComponentTestContext(game);
        test.Client.Actions.Returns(_ => game.GetApplicableEvents(green, false));
        var atomics = green.Card(TreacheryCardType.Metheor)!;
        var weather = green.Card(TreacheryCardType.StormSpell)!;
        var skin = DefaultSkin.Default;

        var panel = test.RenderContext.Render<PlayerPanel>(p => p.Add(x => x.ShownPlayer, green));
        Assert.HasCount(2, panel.FindAll("button.player-hand-card.is-card-use-available"));

        GameEvent first = atomicsFirst ? new MetheorPlayed(game, Faction.Green) : new StormSpellPlayed(game, Faction.Green) { MoveAmount = 3 };
        Assert.IsNull(first.Execute(true, false));
        panel.Render();

        var remaining = panel.FindAll("button.player-hand-card.is-card-use-available");
        Assert.HasCount(1, remaining);
        Assert.AreEqual($"Use {skin.Describe(atomicsFirst ? weather : atomics)}", remaining[0].GetAttribute("aria-label"));
    }
}
