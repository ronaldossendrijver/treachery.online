using System.Text;
using Microsoft.Extensions.Logging;

namespace Treachery.Server;

public partial class GameHub
{
    public async Task<Result<GameInitInfo>> RequestCreateGame(string name, string userToken, string hashedPassword, string? stateData, string? skin)
    {
        if (!UsersByUserToken.TryGetValue(userToken, out var user))
            return Error<GameInitInfo>(ErrorType.UserNotFound);

        var playerNameError = ValidatePlayerName(user.PlayerName);
        if (playerNameError != ErrorType.None)
            return Error<GameInitInfo>(playerNameError);

        var gameName = !string.IsNullOrEmpty(name) ? name : $"{user.PlayerName}'s Game";
        if (gameName.Length > MaximumGameNameLength)
            return Error<GameInitInfo>(ErrorType.GameNameTooLong);

        var passwordError = ValidatePasswordHash(hashedPassword, allowEmpty: true);
        if (passwordError != ErrorType.None)
            return Error<GameInitInfo>(passwordError);

        if (RunningGamesByGameId.Values.Count(g => g.CreatorUserId == user.Id) >= MaximumNumberOfGamesPerPlayer)
            return Error<GameInitInfo>(ErrorType.TooManyGames);

        var game = new Game();
        if (!string.IsNullOrEmpty(stateData))
        {
            var state = GameState.Load(stateData);
            var errorMessage = Game.TryLoad(state, new Participation(), false, false, out var loadedGame);

            if (errorMessage == null && loadedGame != null)
            {
                game = loadedGame;
                if (!EnableSecondEdition && game.SecondEdition)
                    return Error<GameInitInfo>(ErrorType.InvalidGameEvent, "Second Edition rules are disabled.");
            }
            else
                return Error<GameInitInfo>(ErrorType.InvalidGameEvent, errorMessage?.ToString() ?? "Unknown error");

            if (RequiresMembershipFor(user, game))
                return Error<GameInitInfo>(ErrorType.MembershipRequired);
        }

        var gameId = Guid.NewGuid().ToString();
        var managedGame = new ManagedGame
        {
            CreationDate = DateTimeOffset.Now,
            LastActivity = DateTimeOffset.Now,
            CreatorUserId = user.Id,
            GameId = gameId,
            Game = game,
            Participation = game.Participation,
            Name = gameName,
            HashedPassword = hashedPassword,
            ObserversRequirePassword = false
        };
        
        RunningGamesByGameId[gameId] = managedGame;

        game.AddPlayer(user.Id, user.PlayerName);
        game.SetOrUnsetHost(user.Id);
        await AddToGroup(gameId, user.Id, Context.ConnectionId);
        
        if (!string.IsNullOrEmpty(skin))
            await Clients.Group(gameId).HandleSetSkin(skin);
        
        await PersistGameIfNeeded(managedGame);
        await LogUsage(UsageEventType.GameCreated, user.Id, gameId,
            string.IsNullOrEmpty(stateData) ? null : new UsageData { FromSavegame = true });
        
        return Success(new GameInitInfo
        {
            GameId = gameId, 
            GameState = GameState.GetStateAsString(game),
            GameName = managedGame.Name,
            Participation = game.Participation
        });
    }

    public async Task<Result<ServerStatus>> RequestScheduleGame(string userToken, DateTimeOffset dateTime, Ruleset? ruleset,
        int numberOfPlayers, int maximumTurns, List<Faction> allowedFactionsInPlay, bool asyncPlay)
    {
        if (!UsersByUserToken.TryGetValue(userToken, out var user))
            return Error<ServerStatus>(ErrorType.UserNotFound);

        if (!EnableSecondEdition && ruleset == Ruleset.SecondEdition)
            return Error<ServerStatus>(ErrorType.InvalidGameEvent);

        var playerNameError = ValidatePlayerName(user.PlayerName);
        if (playerNameError != ErrorType.None)
            return Error<ServerStatus>(playerNameError);

        if (ScheduledGamesByGameId.Values.Count(g => g.CreatorUserId == user.Id) >= 3)
            return Error<ServerStatus>(ErrorType.TooManyScheduledGames);

        var gameId = Guid.NewGuid().ToString();
        var scheduledGame = new ScheduledGame
        {
            ScheduledGameId = gameId,
            DateTime = dateTime,
            CreatorUserId = user.Id,
            CreatorPlayerName = user.PlayerName,
            Ruleset = ruleset,
            NumberOfPlayers = numberOfPlayers,
            MaximumTurns = maximumTurns,
            AllowedFactionsInPlay = allowedFactionsInPlay,
            AsyncPlay = asyncPlay,
            SubscribedUsers = { [user.Id] = SubscriptionType.CertainAsHost }
        };

        ScheduledGamesByGameId[gameId] = scheduledGame;
        await LogUsage(UsageEventType.GameScheduled, user.Id, gameId, new UsageData { Players = numberOfPlayers, AsyncPlay = asyncPlay, Ruleset = ruleset?.ToString() });
        
        UpdateServerStatusIfNeeded(true);
        await Task.CompletedTask;
        
        return Success(FilteredServerStatus(GameListScope.Active, user.Id));
    }
    
    public async Task<Result<ServerStatus>> RequestCancelGame(string userToken, string scheduledGameId)
    {
        if (!UsersByUserToken.TryGetValue(userToken, out var user))
            return Error<ServerStatus>(ErrorType.UserNotFound);
        
        if (!ScheduledGamesByGameId.TryGetValue(scheduledGameId, out var scheduledGame)) 
            return Error<ServerStatus>(ErrorType.ScheduledGameNotFound);
        
        if (user.Id != scheduledGame.CreatorUserId)
            return Error<ServerStatus>(ErrorType.NoHost);

        ScheduledGamesByGameId.Remove(scheduledGameId, out _);
        await LogUsage(UsageEventType.ScheduledGameCancelled, user.Id, scheduledGameId);
        
        UpdateServerStatusIfNeeded(true);
        await Task.CompletedTask;
        
        return Success(FilteredServerStatus(GameListScope.Active, user.Id));
    }
    
    public async Task<VoidResult> RequestLoadGame(string userToken, string gameId, string stateData, string skin)
    {
        if (!AreValid(userToken, gameId, out var user, out var game, out var error))
            return error;
        
        if (!game.Game.IsHost(user.Id))
            return Error(ErrorType.NoHost);
        
        var state = GameState.Load(stateData);
        var errorMessage = Game.TryLoad(state, game.Game.Participation, false, false, out var loadedGame);

        if (errorMessage != null || loadedGame is null)
            return Error(ErrorType.InvalidGameEvent, errorMessage?.ToString() ?? "Unknown error");

        if (RequiresMembershipFor(user, loadedGame))
            return Error(ErrorType.MembershipRequired);

        return await game.ProcessEventAsync(async () =>
        {
            if (loadedGame.Seed != game.Game.Seed)
                loadedGame.ResetSeats();

            game.Game = loadedGame;
            game.Participation = loadedGame.Participation;
            await Clients.Group(gameId).HandleLoadGame(new GameInitInfo
            {
                GameId = gameId,
                GameState = stateData,
                GameName = game.Name,
                Participation = game.Game.Participation
            });

            if (!string.IsNullOrEmpty(skin))
                await Clients.Group(gameId).HandleSetSkin(skin);
        
            await PersistGameIfNeeded(game);
            await LogUsage(UsageEventType.GameLoaded, user.Id, gameId);

            ScheduleBotEvent(game);
            return Success();
        });
    }

    public async Task<VoidResult> RequestAssignSeats(string userToken, string gameId, Dictionary<int, int> assignment)
    {
        if (!AreValid(userToken, gameId, out var user, out var game, out var error))
            return error;

        if (!game.Game.IsHost(user.Id))
            return Error(ErrorType.NoHost);

        game.Game.Participation.SeatedPlayers = assignment;
        await Clients.Group(gameId).HandleAssignSeats(assignment);
        
        await PersistGameIfNeeded(game);

        ScheduleBotEvent(game);
        return Success();
    }

    public async Task<Result<GameInitInfo>> RequestJoinGame(string userToken, string gameId, string hashedPassword, int seat)
    {
        if (!AreValid<GameInitInfo>(userToken, gameId, out var user, out var game, out var error, allowUnloaded: true))
            return error;

        if (!game.Participation.SeatedPlayers.ContainsKey(user.Id))
        {
            var playerNameError = ValidatePlayerName(user.PlayerName);
            if (playerNameError != ErrorType.None)
                return Error<GameInitInfo>(playerNameError);

            if (!string.IsNullOrEmpty(game.HashedPassword) && !game.HashedPassword.Equals(hashedPassword))
                return Error<GameInitInfo>(ErrorType.IncorrectGamePassword);
        }

        var loadResult = await EnsureGameLoaded(game);
        if (!loadResult.Success)
            return Error<GameInitInfo>(loadResult.Error, loadResult.ErrorDetails);
        
        if (!game.Game.IsPlayer(user.Id))
        {
            var playerNameError = ValidatePlayerName(user.PlayerName);
            if (playerNameError != ErrorType.None)
                return Error<GameInitInfo>(playerNameError);

            if (!string.IsNullOrEmpty(game.HashedPassword) && !game.HashedPassword.Equals(hashedPassword))
                return Error<GameInitInfo>(ErrorType.IncorrectGamePassword);
        
            if (!game.Game.IsOpen(seat))
                return Error<GameInitInfo>(ErrorType.SeatNotAvailableNotOpen);
            
            if (game.Game.WasKicked(user.Id))
                return Error<GameInitInfo>(ErrorType.SeatNotAvailableKicked);
            
            if (seat >= 0)
            {
                var currentUserId = game.Game.UserIdInSeat(seat);
                if (currentUserId >= 0)
                {
                    game.Game.RemoveUser(currentUserId, false);
                    await Clients.Group(gameId).HandleRemoveUser(currentUserId, false);
                }
            }
            
            game.Game.AddPlayer(user.Id, user.PlayerName, seat);
            await Clients.Group(gameId).HandleJoinGame(user.Id, user.PlayerName, seat);
            await LogUsage(UsageEventType.GameJoined, user.Id, gameId, new UsageData { Turn = game.Game.CurrentTurn });
            
            if (game.Game.NumberOfSeatedPlayers == 1 || game.CreatorUserId == user.Id)
            {
                game.Game.SetOrUnsetHost(user.Id);
                await Clients.Group(gameId).HandleSetOrUnsetHost(user.Id);
            }
        }
      
        await AddToGroup(gameId, user.Id, Context.ConnectionId);

        var resumedByHost = game.Game.IsHost(user.Id);
        if (resumedByHost)
            game.LastActivity = DateTimeOffset.Now;
        
        await PersistGameIfNeeded(game);

        if (resumedByHost)
            UpdateServerStatusIfNeeded(true);
        
        if (game.Game.NumberOfSeatedPlayers == 1)
            ScheduleBotEvent(game);
            
        return Success(new GameInitInfo
        {
            GameId = gameId, 
            GameState = GameState.GetStateAsString(game.Game), 
            GameName = game.Name,
            Participation = game.Game.Participation
        });
    }
    
    public async Task<Result<ServerStatus>> RequestSubscribeGame(string userToken, string? gameId, SubscriptionType subscription)
    {
        if (gameId == null)
            return Error<ServerStatus>(ErrorType.GameNotFound);
        
        if (!UsersByUserToken.TryGetValue(userToken, out var user))
        {
            return Error<ServerStatus>(ErrorType.UserNotFound);
        }
        
        if (!ScheduledGamesByGameId.TryGetValue(gameId, out var game))
        {
            return Error<ServerStatus>(ErrorType.GameNotFound);
        }

        game.SubscribedUsers[user.Id] = subscription;

        UpdateServerStatusIfNeeded(true);

        await Task.CompletedTask;
        
        return Success(FilteredServerStatus(GameListScope.Active, user.Id));
    }

    public async Task<VoidResult> RequestOpenOrCloseSeat(string userToken, string gameId, int seat)
    {
        if (!AreValid(userToken, gameId, out var user, out var game, out var error))
            return error;
        
        if (!game.Game.IsHost(user.Id))
            return Error(ErrorType.NoHost);

        game.Game.OpenOrCloseSeat(seat);
        await Clients.Group(gameId).HandleOpenOrCloseSeats([seat]);
        
        await PersistGameIfNeeded(game);
        
        return Success();
    }
    
    public async Task<VoidResult> RequestSetOrUnsetHost(string userToken, string gameId, int userId)
    {
        if (!AreValid(userToken, gameId, out var host, out var game, out var error))
            return error;

        if (!game.Game.IsHost(host.Id))
            return Error(ErrorType.NoHost);

        if (userId == host.Id && game.Game.NumberOfHosts <= 1) 
            return Error(ErrorType.CannotRemoveLastHost);
        
        game.Game.SetOrUnsetHost(userId);
        await Clients.Group(gameId).HandleSetOrUnsetHost(userId);
        
        await PersistGameIfNeeded(game);
        
        return Success();
    }

    public async Task<Result<ServerStatus>> RequestLeaveGame(string userToken, string gameId)
    {
        if (!AreValid<ServerStatus>(userToken, gameId, out var user, out var game, out var error))
            return error;
        
        if (game.Game.IsHost(user.Id) && game.Game.NumberOfHosts == 1)
            foreach (var id in game.Game.Participation.SeatedPlayers.Keys.Where(playerUserId =>
                         playerUserId != user.Id))
            {
                game.Game.SetOrUnsetHost(id);
                await Clients.Group(gameId).HandleSetOrUnsetHost(id);
            }
                
        game.Game.RemoveUser(user.Id, false);
        await Clients.Group(gameId).HandleRemoveUser(user.Id, false);
        await RemoveFromGroup(gameId, user.Id);
        await LogUsage(UsageEventType.GameLeft, user.Id, gameId, new UsageData { Turn = game.Game.CurrentTurn });
        
        await PersistGameIfNeeded(game);
        
        ScheduleBotEvent(game);
        UpdateServerStatusIfNeeded(true);
        
        return Success(FilteredServerStatus(GameListScope.Active, user.Id));
    }

    public async Task<VoidResult> RequestKick(string userToken, string gameId, int userId)
    {
        if (!AreValid(userToken, gameId, out var user, out var game, out var error))
            return error;

        if (!game.Game.IsHost(user.Id))
            return Error(ErrorType.NoHost);
        
        game.Game.RemoveUser(userId, true);
        await Clients.Group(gameId).HandleRemoveUser(userId, true);
        await RemoveFromGroup(gameId, userId);
        
        await PersistGameIfNeeded(game);
        
        ScheduleBotEvent(game);
        return Success();
    }
    
    public async Task<VoidResult> RequestUpdateSettings(string userToken, string gameId, GameSettings settings)
    {
        if (!AreValid(userToken, gameId, out var user, out var game, out var error))
            return error;

        if (!EnableSecondEdition && settings.InitialRules.Contains(Rule.SE_Core))
            return Error(ErrorType.InvalidGameEvent);
        
        if (game.CreatorUserId != user.Id)
            return Error(ErrorType.NoCreator);

        game.Game.Settings = settings;
        
        await Clients.Group(gameId).HandleUpdateSettings(settings);
        
        await PersistGameIfNeeded(game);
        
        return Success();
    }
    
    public async Task<Result<ServerStatus>> RequestCloseGame(string userToken, string gameId)
    {
        if (!AreValid<ServerStatus>(userToken, gameId, out var user, out var game, out var error, allowUnloaded: true))
            return error;
        
        if (game.CreatorUserId != user.Id)
            return Error<ServerStatus>(ErrorType.NoCreator);

        foreach (var userId in game.Participation.PlayerNames.Keys)
        {
            await Clients.Group(gameId).HandleRemoveUser(userId, true);
            await RemoveFromGroup(gameId, userId);
        }

        RunningGamesByGameId.Remove(gameId, out _);
        
        await EraseGame(game);
        await LogUsage(UsageEventType.GameClosed, user.Id, gameId, ClosedGameUsageData(game, false));
        
        UpdateServerStatusIfNeeded(true);
        return Success(FilteredServerStatus(GameListScope.Active, user.Id));
    }

    private async Task AddToGroup(string gameId, int userId, string connectionId)
    {
        await Groups.AddToGroupAsync(connectionId, gameId);
        if (!ConnectionInfoByUserId.TryGetValue(userId, out var value))
        {
            value = new UserConnections();
            ConnectionInfoByUserId[userId] = value;
        }

        value.SetConnectionId(gameId, Context.ConnectionId);
    }
    
    private async Task RemoveFromGroup(string gameId, int userId)
    {
        if (ConnectionInfoByUserId.TryGetValue(userId, out var connectionInfo) &&
            connectionInfo.TryGetConnectionId(gameId, out var connectionId))
        {
            connectionInfo.RemoveConnectionId(gameId);
            await Groups.RemoveFromGroupAsync(connectionId, gameId);
        }
    }

    public async Task<Result<GameInitInfo>> RequestObserveGame(string userToken, string gameId, string hashedPassword)
    {
        if (!AreValid<GameInitInfo>(userToken, gameId, out var user, out var game, out var error, allowUnloaded: true))
            return error;

        if (!game.Participation.Observers.Contains(user.Id))
        {
            var playerNameError = ValidatePlayerName(user.PlayerName);
            if (playerNameError != ErrorType.None)
                return Error<GameInitInfo>(playerNameError);

            if (game.ObserversRequirePassword && !string.IsNullOrEmpty(game.HashedPassword) &&
                !game.HashedPassword.Equals(hashedPassword))
                return Error<GameInitInfo>(ErrorType.IncorrectGamePassword);

            if (game.Participation.SeatedPlayers.ContainsKey(user.Id))
                return Error<GameInitInfo>(ErrorType.AlreadyPlayer);
        }

        var loadResult = await EnsureGameLoaded(game);
        if (!loadResult.Success)
            return Error<GameInitInfo>(loadResult.Error, loadResult.ErrorDetails);

        if (!game.Game.IsObserver(user.Id))
        {
            var playerNameError = ValidatePlayerName(user.PlayerName);
            if (playerNameError != ErrorType.None)
                return Error<GameInitInfo>(playerNameError);

            if (game.ObserversRequirePassword && !string.IsNullOrEmpty(game.HashedPassword) &&
                !game.HashedPassword.Equals(hashedPassword))
                return Error<GameInitInfo>(ErrorType.IncorrectGamePassword);

            if (game.Game.IsPlayer(user.Id))
                return Error<GameInitInfo>(ErrorType.AlreadyPlayer);

            game.Game.AddObserver(user.Id, user.PlayerName);
            await Clients.Group(gameId).HandleObserveGame(user.Id, user.PlayerName);
            await LogUsage(UsageEventType.GameObserved, user.Id, gameId);
        }

        await AddToGroup(gameId, user.Id, Context.ConnectionId);
        
        await PersistGameIfNeeded(game);
        
        ScheduleBotEvent(game);

        return Success(new GameInitInfo
        {
            GameId = gameId,
            GameState = GameState.GetStateAsString(game.Game),
            GameName = game.Name,
            Participation = game.Game.Participation
        });
    }

    public async Task<Result<GameInitInfo>> RequestReconnectGame(string userToken, string gameId)
    {
        if (!AreValid<GameInitInfo>(userToken, gameId, out var user, out var game, out var error, allowUnloaded: true))
            return error;

        if (!game.Participation.PlayerNames.ContainsKey(user.Id))
            return Error<GameInitInfo>(ErrorType.UserNotInGame);

        var loadResult = await EnsureGameLoaded(game);
        if (!loadResult.Success)
            return Error<GameInitInfo>(loadResult.Error, loadResult.ErrorDetails);
        
        if (!game.Game.IsParticipant(user.Id))
            return Error<GameInitInfo>(ErrorType.UserNotInGame);

        await AddToGroup(gameId, user.Id, Context.ConnectionId);

        return await GetGameStateForClient(game);
    }
    
    public async Task<Result<GameInitInfo>> RequestGameState(string userToken, string gameId)
    {
        if (!AreValid<GameInitInfo>(userToken, gameId, out var user, out var game, out var error))
            return error;

        if (!game.Game.IsParticipant(user.Id))
            return Error<GameInitInfo>(ErrorType.UserNotInGame);

        return await GetGameStateForClient(game);
    }

    private Task<Result<GameInitInfo>> GetGameStateForClient(ManagedGame game)
    {
        var supportsCompression = Context.GetHttpContext()?.Request.Query[GameInitInfo.CompressedStateQueryParameter].ToString() == "1";
        return game.ProcessEventAsync(async () => Success(new GameInitInfo
        {
            GameId = game.GameId,
            GameState = supportsCompression ? string.Empty : GameState.GetStateAsString(game.Game),
            CompressedGameState = supportsCompression
                ? await GameState.GetCompressedStateAsync(game.Game, Context.ConnectionAborted)
                : null,
            GameName = game.Name,
            Participation = game.Game.Participation
        }));
    }

    public Task<Result<int>> RequestGameEventCount(string userToken, string gameId)
    {
        if (!AreValid<int>(userToken, gameId, out var user, out var game, out var error))
            return Task.FromResult(error);

        if (!game.Game.IsParticipant(user.Id))
            return Task.FromResult(Error<int>(ErrorType.UserNotInGame));

        return Task.FromResult(Success(game.Game.EventCount));
    }

    public async Task<VoidResult> RequestSetSkin(string userToken, string gameId, string skin)
    {
        if (!AreValid(userToken, gameId, out var user, out var game, out var error))
            return error;

        if (!game.Game.IsHost(user.Id))
            return Error(ErrorType.NoHost);

        await Clients.Group(gameId).HandleSetSkin(skin);
        
        return Success();
    }

    public async Task<VoidResult> RequestUndo(string userToken, string gameId, int untilEventNr)
    {
        if (!AreValid(userToken, gameId, out var user, out var game, out var error))
            return error;

        if (!game.Game.IsHost(user.Id))
            return Error(ErrorType.NoHost);

        return await game.ProcessEventAsync(async () =>
        {
            game.Game = game.Game.Undo(untilEventNr);
            await Clients.Group(gameId).HandleUndo(untilEventNr);

            game.LastActivity = DateTimeOffset.Now;
            await PersistGameIfNeeded(game);
            ScheduleBotEvent(game);
            return Success();
        });
    }

    public async Task<VoidResult> RequestRestoreRecentlyUndone(string userToken, string gameId)
    {
        if (!AreValid(userToken, gameId, out var user, out var game, out var error))
            return error;

        if (!game.Game.IsHost(user.Id))
            return Error(ErrorType.NoHost);

        return await game.ProcessEventAsync(async () =>
        {
            game.Game = game.Game.RestoreRecentlyUndone();
            await Clients.Group(gameId).HandleRestoreRecentlyUndone();

            game.LastActivity = DateTimeOffset.Now;
            await PersistGameIfNeeded(game);
            ScheduleBotEvent(game);
            return Success();
        });
    }

    public async Task<VoidResult> RequestDismissRecentlyUndone(string userToken, string gameId)
    {
        if (!AreValid(userToken, gameId, out var user, out var game, out var error))
            return error;

        if (!game.Game.IsHost(user.Id))
            return Error(ErrorType.NoHost);

        return await game.ProcessEventAsync(async () =>
        {
            game.Game = game.Game.DismissRecentlyUndone();
            await Clients.Group(gameId).HandleDismissRecentlyUndone();

            game.LastActivity = DateTimeOffset.Now;
            await PersistGameIfNeeded(game);
            ScheduleBotEvent(game);
            return Success();
        });
    }

    public async Task<VoidResult> RequestSetBotSpeed(string userToken, string gameId, int speed)
    {
        if (!AreValid(userToken, gameId, out var user, out var game, out var error))
            return error;

        if (!game.Game.IsHost(user.Id))
            return Error(ErrorType.NoHost);

        game.Game.Participation.BotsSpeed = speed;
        await Clients.All.HandleBotSpeed(game.Game.Participation.BotsSpeed);
        
        await PersistGameIfNeeded(game);

        ScheduleBotEvent(game);
        return Success();
    }

    public async Task<Result<ServerStatus>> RequestHeartbeat(string userToken, GameListScope scope)
    {
        if (!UsersByUserToken.TryGetValue(userToken, out var loggedInUser))
            return Error<ServerStatus>(ErrorType.UserNotFound);

        await RunTasksIfNeeded();

        loggedInUser.LastSeenDateTime = DateTime.Now;
        await LogUserActive(loggedInUser.Id);

        return Success(FilteredServerStatus(scope, loggedInUser.Id));
    }

    private static ServerStatus FilteredServerStatus(GameListScope scope, int userId)
    {
        switch (scope)
        {
            case GameListScope.Active:
            {
                var lastActiveGameThreshold = DateTimeOffset.Now.AddMinutes(-ActiveGameThresholdMinutes);
                var filteredServerStatus = new ServerStatus
                {
                    RunningGames = RunningGames.Where(mg => mg.LastActivity >= lastActiveGameThreshold || mg.YouAreIn(userId)).ToArray(),
                    OwnGames = RunningGames.Where(mg => mg.CreatorId == userId).ToArray(),
                    ScheduledGames = ScheduledGames,
                    RecentlySeenUsers = RecentlySeenUsers,
                };
                return filteredServerStatus;
            }
            
            case GameListScope.All:
            {
                var recentGames = RunningGames
                    .Where(game => game.CreationDate >= DateTimeOffset.Now.AddMonths(-1))
                    .ToArray();
                var completeServerStatus = new ServerStatus
                {
                    RunningGames = recentGames,
                    OwnGames = recentGames.Where(mg => mg.CreatorId == userId).ToArray(),
                    ScheduledGames = ScheduledGames,
                    RecentlySeenUsers = RecentlySeenUsers,
                };
                return completeServerStatus;
            }

            case GameListScope.None:
            default:
            {
                var minimalServerStatus = new ServerStatus
                {
                    RunningGames = [],
                    OwnGames = [],
                    ScheduledGames = [],
                    RecentlySeenUsers = RecentlySeenUsers,
                };
            
                return minimalServerStatus;
            }
        }
    }

    private async Task RunTasksIfNeeded()
    {
        CleanupScheduledGamesIfNeeded();
        await PersistScheduledGamesIfNeeded();
        await CleanupUserTokensIfNeeded();
        UpdateServerStatusIfNeeded();
    }

    private void UpdateServerStatusIfNeeded(bool forceUpdate = false)
    {
        var now = DateTimeOffset.Now;
        
        if (!forceUpdate && LastUpdatedServerStatus.AddMilliseconds(ServerStatusFrequencyMs) > now)
            return;

        RunningGames = RunningGamesByGameId.Values.Select(ExtractGameInfo).ToArray();

        ScheduledGames = ScheduledGamesByGameId.Values.Select(ExtractScheduledGameInfo).ToArray();

        RecentlySeenUsers = UsersByUserToken
            .Where(u => u.Value.LastSeenDateTime.AddMinutes(1) > now)
            .Select(u => new LoggedInUserInfo
            {
                Id = u.Value.Id,
                Status = u.Value.Status,
                Name = u.Value.User.PlayerName,
                LastSeen = u.Value.LastSeenDateTime,
            })
            .ToArray();
        
        LastUpdatedServerStatus = DateTimeOffset.Now;
    }

    private static ScheduledGameInfo ExtractScheduledGameInfo(ScheduledGame g) => new()
    {
        ScheduledGameId = g.ScheduledGameId,
        Ruleset = g.Ruleset,
        AsyncPlay = g.AsyncPlay,
        DateTime = g.DateTime,
        CreatorUserId = g.CreatorUserId,
        CreatorName = g.CreatorPlayerName,
        NumberOfPlayers = g.NumberOfPlayers,
        MaximumTurns = g.MaximumTurns,
        Subscribers = g.SubscribedUsers,
        SubscriberNames = g.SubscribedUsers.Keys.ToDictionary(x => x, x => UsersById.TryGetValue(x, out var user) ? user.Name : "?"),
        AllowedFactionsInPlay = g.AllowedFactionsInPlay
    };
    

    private async Task<bool> SendEndOfGameMail(ManagedGame game)
    {
        var from = Configuration["GameEndEmailFrom"];
        var to = Configuration["GameEndEmailTo"];
        if (string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to))
        {
            Logger.LogWarning("Cannot email the savegame for game {GameId}: configure GameEndEmailFrom and GameEndEmailTo.", game.GameId);
            return false;
        }
        
        var info = ExtractGameInfo(game);
        var subject = $"{info.Name} ({info.NrOfPlayers} Players, {info.NrOfBots} Bots, Turn {info.Turn} - {info.Ruleset})";

        var sb = new StringBuilder();
        sb.AppendLine("<h1>Player table in HTML format</h1>");
        sb.AppendLine("<table>");
        sb.AppendLine("<thead>");
        sb.AppendLine("<tr><th>Faction</th><th>Seat</th><th>UserId</th>");
        sb.AppendLine("</thead>");
        sb.AppendLine("<tbody>");
        foreach (var player in game.Game.Players)
        {
            sb.AppendLine($"<tr><td>{DefaultSkin.Default.Describe(player.Faction)}</td><td>{player.Seat}</td><td>{game.Game.UserIdInSeat(player.Seat)}</td></tr>");
        }
        sb.AppendLine("</tbody>");
        sb.AppendLine("</table>");
        sb.AppendLine("<h1>Player table in CSV format</h1>");
        sb.AppendLine("<p>");
        sb.AppendLine("Faction;Seat;UserId");
        foreach (var player in game.Game.Players)
        {
            sb.AppendLine($"{DefaultSkin.Default.Describe(player.Faction)};{player.Seat};{game.Game.UserIdInSeat(player.Seat)}");
        }
        sb.AppendLine("</p>");
        
        using MailMessage mailMessage = new()
        {
            From = new MailAddress(from),
            Subject = subject,
            IsBodyHtml = true,
            Body = sb.ToString(),
            Priority = info.NrOfBots < 0.5f * info.NrOfPlayers ? MailPriority.Normal : MailPriority.Low
        };

        mailMessage.To.Add(new MailAddress(to));
        mailMessage.Attachments.Add(new Attachment(GenerateStreamFromString(GameState.GetStateAsString(game.Game)),
            "savegame" + DateTime.Now.ToString("yyyyMMdd.HHmm") + ".json"));

        if (!await SendMail(mailMessage, game.GameId))
            return false;

        Logger.LogInformation("SMTP accepted the savegame email for game {GameId}.", game.GameId);
        return true;
    }
    
    private GameInfo ExtractGameInfo(ManagedGame managedGame)
    {
        var common = new GameInfo
        {
            GameId = managedGame.GameId,
            CreatorId = managedGame.CreatorUserId,
            CreatorUsername = UsersById.TryGetValue(managedGame.CreatorUserId, out var creator) ? creator.Name : "?",
            CreationDate = managedGame.CreationDate,
            LastActivity = managedGame.LastActivity,
            Name = managedGame.Name,
            HasPassword = !string.IsNullOrEmpty(managedGame.HashedPassword),
            SeatedPlayers = managedGame.Participation.SeatedPlayers
        };

        GameInfo? details;
        if (managedGame.IsLoaded)
        {
            details = GameInfo.FromGame(managedGame.Game);
            GameInfoSummaryCache.Set(managedGame.GameId, details);
        }
        else
        {
            GameInfoSummaryCache.TryGet(managedGame.GameId, out details);
        }

        return new GameInfo
        {
            GameId = common.GameId,
            CreatorId = common.CreatorId,
            CreatorUsername = common.CreatorUsername,
            CreationDate = common.CreationDate,
            LastActivity = common.LastActivity,
            Name = common.Name,
            HasPassword = common.HasPassword,
            RequiresLoad = !managedGame.IsLoaded,
            HasDetails = details?.HasDetails == true,
            FactionsInPlay = details?.FactionsInPlay ?? [],
            NrOfBots = details?.NrOfBots ?? 0,
            AdvancedBots = details?.AdvancedBots ?? false,
            Ruleset = details?.Ruleset ?? default,
            MainPhase = details?.MainPhase ?? default,
            Phase = details?.Phase ?? default,
            Turn = details?.Turn ?? 0,
            MaxPlayers = details?.MaxPlayers ?? 0,
            MaxTurns = details?.MaxTurns ?? 0,
            NrOfPlayers = managedGame.Participation.SeatedPlayers.Count,
            SeatedPlayers = managedGame.Participation.SeatedPlayers,
            AvailableSeats = details?.AvailableSeats ?? []
        };
    }
}