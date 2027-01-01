/*
 * Copyright (C) 2020-2025 Ronald Ossendrijver (admin@treachery.online)
 * This program is free software: you can redistribute it and/or modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of the License, or (at your option) any later version. This
 * program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU General Public License for more details. You should have
 * received a copy of the GNU General Public License along with this program. If not, see <http://www.gnu.org/licenses/>.
 */

using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net.Http;
using System.Net.WebSockets;
using System.Threading;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;

namespace Treachery.Client;

public class Client : IGameService, IGameClient, IAsyncDisposable
{
    //General info
    public ServerInfo? ServerInfo { get; private set; }
    private Skin _baseSkin = DefaultSkin.Default;
    private Skin? _secondEditionSkin;
    public Skin BaseSkin => _baseSkin;
    public Skin CurrentSkin
    {
        get => Game?.SecondEdition == true
            ? _secondEditionSkin ??= _baseSkin == DefaultSkin.Default ? DefaultSkin.SecondEdition : _baseSkin.ForSecondEdition()
            : _baseSkin;
        set
        {
            _baseSkin = value;
            _secondEditionSkin = null;
        }
    }
    public bool IsConnected => _connection.State == HubConnectionState.Connected;
    
    //Admin info
    public AdminInfo AdminInfo { get; private set; } = null!;
    public ErrorLogInfo[] ErrorLogs { get; private set; } = [];
    public UsageStatsInfo? UsageStats { get; private set; }
    
    //Server info
    public bool IsAdmin { get; set; } = false;
    public GameInfo[] OwnGames { get; private set; } = [];
    public GameInfo[] ActiveGames { get; private set; } = [];
    public GameInfo[] ActiveGamesWithOpenSeats { get; private set; } = [];
    public GameInfo[] ActiveGamesWithoutOpenSeats { get; private set; } = [];
    public ScheduledGameInfo[] ScheduledGames { get; private set; } = [];
    public Dictionary<int,LoggedInUserInfo> RecentlySeenUsers { get; private set; } = [];
    
    //Logged in player
    private LoginInfo? LoginInfo { get; set; }
    private string? StoredPassword { get; set; }
    
    [MemberNotNullWhen(true, nameof(UserToken), nameof(UserId))]
    public bool LoggedIn => LoginInfo != null;
    
    private string? UserToken => LoginInfo?.Token;
    public int? UserId => LoginInfo?.UserId ?? -1;
    public string? UserName => LoginInfo?.UserName;
    public string? UserEmail => LoginInfo?.Email;
    
    //Membership
    public DateTimeOffset? MembershipValidUntil => LoginInfo?.MembershipValidUntil;
    public bool IsMember => Membership.IsActive(MembershipValidUntil);
    public bool HasStripeCustomer => LoginInfo?.HasStripeCustomer == true;
    public bool IsAdminUser => LoggedIn && ServerInfo != null && string.Equals(UserName, ServerInfo.AdminName, StringComparison.OrdinalIgnoreCase);
    public bool CanUseAdvancedBots => ServerInfo is { AdvancedBotsAvailable: true } && (!ServerInfo.MembershipRequired || IsMember || IsAdminUser);
    public bool EnableSecondEdition => ServerInfo?.EnableSecondEdition == true;
    
    //Game in progress
    public Game? Game { get; private set; }
    public string? GameName { get; private set; }
    public string? GameId { get; private set; }
    public GameStatus? Status { get; private set; }
    public List<Type> Actions { get; private set; } = []; 
    private bool ReseatRequested { get; set; }

    [MemberNotNullWhen(true, nameof(Game), nameof(GameId))]
    public bool InGame => Game != null;

    public bool PlayersNeedSeating
        => InGame && (ReseatRequested || Game.CurrentPhase >= Phase.TradingFactions &&
            Game.Participation.SeatedPlayers.ContainsValue(-1));
    
    public Player? Player => Game?.GetPlayerByUserId(UserId);
    public string? PlayerName => LoginInfo?.PlayerName;
    public UserStatus? UserStatus => LoginInfo != null ? GetUserStatus(LoginInfo.UserId) : Shared.UserStatus.None;
    public Faction? Faction => Player?.Faction;
    public bool IsObserver => InGame && Game.IsObserver(UserId);
    public bool IsHost => InGame && Game.IsHost(UserId);
    public Phase? CurrentPhase => Game?.CurrentPhase;
    
    //Settings
    public float CurrentEffectVolume { get; set; } = -1;
    public float CurrentChatVolume { get; set; } = -1;
    public int BidAutoPassThreshold { get; set; } = 0;
    public bool AutoPass { get; set; }
    public bool KeepAutoPassSetting { get; set; } = false;
    public int Timer { get; set; } = -1;
    public bool MuteGlobalChat { get; set; } = false;

    public event Action RefreshHandler = null!;
    public event Action RefreshPopoverHandler = null!;

    private readonly HubConnection _connection;
    private Browser Browser { get; }
    private readonly ConcurrentQueue<ClientErrorReport> _pendingClientErrors = new();
    private int _pendingClientErrorCount;
    
    public Client(NavigationManager navigationManager, Browser browser)
    {
        Browser = browser;
        
        _connection = new HubConnectionBuilder()
            .AddJsonProtocol(jsonOptions => GameEventJsonTypeInfoResolver.Configure(jsonOptions.PayloadSerializerOptions))
            .WithUrl(navigationManager.ToAbsoluteUri($"/gameHub?{GameInitInfo.CompressedStateQueryParameter}=1"))
            .WithAutomaticReconnect(new RetryPolicy())
            .Build();
        
        _connection.Reconnected += OnReconnected;
        _connection.Closed += OnDisconnected;
        

        RegisterHandlers();
    }
    
    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        _connection.Reconnected -= OnReconnected;
        _connection.Closed -= OnDisconnected;
        await _connection.DisposeAsync();
    }

    public async Task Start(string? userToken = null, string? gameId = null)
    {
        await _connection.StartAsync();
        await Connect();
        await FlushPendingClientErrors();
        
        if (!string.IsNullOrEmpty(userToken) && !string.IsNullOrEmpty(gameId))
        {
            var loginInfo = await _connection.InvokeAsync<Result<LoginInfo>>(nameof(IGameHub.GetLoginInfo), userToken);
            if (loginInfo.Success)
            {
                StoredPassword = null;
                LoginInfo = loginInfo.Contents;
                GameId = gameId;
                await RequestReconnectGame();
            }
        }
        
        _ = Task.Delay(IGameService.HeartbeatDelay).ContinueWith(_ => Heartbeat());
    }
    
    private void RegisterHandlers()
    {
        _connection.On<GameEvent,int>(nameof(HandleGameEvent), HandleGameEvent);
        _connection.On<GameChatMessage>(nameof(HandleChatMessage), HandleChatMessage);
        _connection.On<GlobalChatMessage>(nameof(HandleGlobalChatMessage), HandleGlobalChatMessage);
        _connection.On<GameSettings>(nameof(HandleUpdateSettings), HandleUpdateSettings);
        _connection.On<int>(nameof(HandleSetTimer), HandleSetTimer);
        _connection.On<string>(nameof(HandleSetSkin), HandleSetSkin);
        _connection.On<int>(nameof(HandleUndo), HandleUndo);
        _connection.On(nameof(HandleRestoreRecentlyUndone), HandleRestoreRecentlyUndone);
        _connection.On(nameof(HandleDismissRecentlyUndone), HandleDismissRecentlyUndone);
        _connection.On<int,string,int>(nameof(HandleJoinGame), HandleJoinGame);
        _connection.On<int>(nameof(HandleSetOrUnsetHost), HandleSetOrUnsetHost);
        _connection.On<int,string>(nameof(HandleObserveGame), HandleObserveGame);
        _connection.On<int[]>(nameof(HandleOpenOrCloseSeats), HandleOpenOrCloseSeats);
        _connection.On<int,bool>(nameof(HandleRemoveUser), HandleRemoveUser);
        _connection.On<int>(nameof(HandleBotSpeed), HandleBotSpeed);
        _connection.On<GameInitInfo>(nameof(HandleLoadGame), HandleLoadGame);
        _connection.On<Dictionary<int, int>>(nameof(HandleAssignSeats), HandleAssignSeats);
    }

    public void Refresh(string? source = null)
    {
        RefreshHandler.Invoke();  
    } 

    private void RefreshPopovers() => RefreshPopoverHandler.Invoke();

    public async Task ExitGame()
    {
        Game = null;
        GameName = null;
        GameId = null;
        Status = null;
        Actions = [];
        _ = Browser.StopSounds();
        await SendHeartbeatAndGetServerStatus();
        Refresh(nameof(ExitGame));
    }
    
    //IGameClient methods

    public Task HandleSetTimer(int value)
    {
        Timer = value;
        return Task.CompletedTask;
    }

    public Task HandleJoinGame(int userId, string userName, int seat)
    {
        if (!InGame) return Task.CompletedTask;
        Game.AddPlayer(userId, userName, seat);
        Refresh(nameof(HandleJoinGame));
        return Task.CompletedTask;
    }
    
    public Task HandleUpdateSettings(GameSettings settings)
    {
        if (!InGame) return Task.CompletedTask;
        Game.Settings = settings;
        Refresh(nameof(HandleUpdateSettings));
        return Task.CompletedTask;
    }

    public Task HandleSetOrUnsetHost(int userId)
    {
        if (!InGame) return Task.CompletedTask;
        Game.SetOrUnsetHost(userId);
        Refresh();
        return Task.CompletedTask;
    }

    public Task HandleObserveGame(int userId, string userName)
    {
        if (!InGame) return Task.CompletedTask;
        Game.AddObserver(userId, userName);
        Refresh(nameof(HandleObserveGame));
        return Task.CompletedTask;
    }

    public Task HandleOpenOrCloseSeats(int[] seats)
    {
        if (!InGame) return Task.CompletedTask;
        
        foreach (var seat in seats)
            Game.OpenOrCloseSeat(seat);
        
        Refresh(nameof(HandleOpenOrCloseSeats));
        return Task.CompletedTask;
    }

    public async Task HandleRemoveUser(int userId, bool kick)
    {
        if (!InGame) return;
        
        if (userId == UserId)
        {
            await ExitGame();
        }
        else
        {
            Game.RemoveUser(userId, kick);
            Refresh();
        }
    }

    public Task HandleBotSpeed(int speed)
    {
        if (!InGame) return Task.CompletedTask;
        Game.Participation.BotsSpeed = speed;
        Refresh(nameof(HandleBotSpeed));
        return Task.CompletedTask;
    }

    public async Task HandleGameEvent<TEvent>(TEvent e, int newEventNumber) where TEvent : GameEvent
    {
        if (!LoggedIn || !InGame) return;
        
        Message? resultMessage;
        e.Initialize(Game);
        var expectedEventNumber = Game.EventCount + 1;
        
        if (newEventNumber == expectedEventNumber)
        {
            //This is indeed the next expected event
            resultMessage = e.Execute(false, false);
        }
        else
        {
            //This is not the expected event. Request game state from the server.
            var result = await Invoke<GameInitInfo>(nameof(IGameHub.RequestGameState), UserToken, GameId);
            resultMessage = result is { Success: true, Contents: not null } 
                ? await LoadGame(result.Contents) 
                : Message.Express("Connection error");
        }
        
        if (resultMessage == null)
        {
            await PerformPostEventTasks();
        }
        else
        {
            Support.Log(resultMessage.ToString(CurrentSkin));
        }
    }
    
    public async Task HandleUndo(int untilEventNr)
    {
        if (!InGame)
            return;
        
        try
        {
            Game = Game.Undo(untilEventNr);
            await PerformPostEventTasks();
        }
        catch (Exception ex)
        {
            Support.Log(ex.ToString());
        }
    }

    public async Task HandleRestoreRecentlyUndone()
    {
        
        if (!InGame)
            return;
        
        try
        {
            Game = Game.RestoreRecentlyUndone();
            await PerformPostEventTasks();
        }
        catch (Exception ex)
        {
            Support.Log(ex.ToString());
        }
    }

    public async Task HandleDismissRecentlyUndone()
    {
        if (!InGame)
            return;
        
        try
        {
            Game = Game.DismissRecentlyUndone();
            await PerformPostEventTasks();
        }
        catch (Exception ex)
        {
            Support.Log(ex.ToString());
        }
    }
    
    public async Task HandleSetSkin(string skinData)
    {
        await Browser.SaveStringSetting("treachery.online;setting.skin", skinData);

        CurrentSkin = Skin.Load(skinData, DefaultSkin.Default);

        Message.DefaultDescriber = _baseSkin;

        Refresh(nameof(HandleSetSkin));
        RefreshPopovers();
    }

    public async Task HandleLoadGame(GameInitInfo initInfo) => await LoadGame(initInfo);

    public async Task HandleAssignSeats(Dictionary<int, int> assignment)
    {
        if (!InGame) return;
        Game.Participation.SeatedPlayers = assignment;
        await PerformPostEventTasks();
    }

    public LinkedList<ChatMessage> Messages { get; } = [];
    
    public async Task HandleGlobalChatMessage(GlobalChatMessage m)
    {
        Messages.AddFirst(m);

        if (!MuteGlobalChat)
        {
            await Browser.PlaySound(CurrentSkin.Sound_Chatmessage_URL, CurrentChatVolume);
            Refresh(nameof(HandleGlobalChatMessage));
        }
    }

    public async Task HandleChatMessage(GameChatMessage m)
    {
        if (m.TargetUserId == -1 || m.SourceUserId == -1 || m.SourceUserId == UserId || m.TargetUserId == UserId)
        {
            Messages.AddFirst(m);
            await Browser.PlaySound(CurrentSkin.Sound_Chatmessage_URL, CurrentChatVolume);
            Refresh(nameof(HandleChatMessage));
        }
    }

    public bool InScheduledMaintenance =>
        ServerInfo != null &&
        ServerInfo.ScheduledMaintenance.AddMinutes(15) > DateTime.UtcNow &&
        ((InGame && ServerInfo.ScheduledMaintenance.Subtract(DateTime.UtcNow).TotalHours < 6 && CurrentPhase <= Phase.AwaitingPlayers) ||
         ServerInfo.ScheduledMaintenance.Subtract(DateTime.UtcNow).TotalHours < 1);
  
    public event EventHandler<Location>? OnLocationSelected;
    public event EventHandler<Location>? OnLocationSelectedWithCtrlOrAlt;
    public event EventHandler<Location>? OnLocationSelectedWithShift;
    public event EventHandler<Location>? OnLocationSelectedWithShiftAndWithCtrlOrAlt;

    public void LocationClick(LocationEventArgs? e)
    {
        if (e?.Location is not { } location) return;
        
        if (e.ShiftKey)
        {
            if (e.CtrlKey || e.AltKey)
                OnLocationSelectedWithShiftAndWithCtrlOrAlt?.Invoke(this, location);
            else
                OnLocationSelectedWithShift?.Invoke(this, location);
        }
        else
        {
            if (e.CtrlKey || e.AltKey)
                OnLocationSelectedWithCtrlOrAlt?.Invoke(this, location);
            else
                OnLocationSelected?.Invoke(this, location);
        }
    }

    //Authentication
    
    public async Task<Result<LoginInfo>> RequestCreateUser(string userName, string hashedPassword, string email, string playerName)
    {
        var result = await WithBusyButton(() => _connection.InvokeAsync<Result<LoginInfo>>(nameof(IGameHub.RequestCreateUser), userName, hashedPassword, email, playerName));

        if (result.Success)
        {
            StoredPassword = hashedPassword;
            LoginInfo = result.Contents;
            Refresh(nameof(RequestCreateUser));
        }

        return result;
    }

    public async Task<Result<LoginInfo>> RequestLogin(string userName, string hashedPassword)
    {
        var result = await WithBusyButton(() => _connection.InvokeAsync<Result<LoginInfo>>(nameof(IGameHub.RequestLogin), Game.LatestVersion, userName, hashedPassword));

        if (result.Success)
        {
            StoredPassword = hashedPassword;
            LoginInfo = result.Contents;
            await SendHeartbeatAndGetServerStatus();
            return result;
        }

        StoredPassword = null;
        LoginInfo = null;
        Refresh(nameof(RequestLogin));
        
        return result;
    }

    public void Logout()
    {
        StoredPassword = null;
        LoginInfo = null;
        Refresh(nameof(Logout));
    }

    public async Task<VoidResult> RequestPasswordReset(string usernameOrEmail) 
        => await WithBusyButton(() => _connection.InvokeAsync<VoidResult>(nameof(IGameHub.RequestPasswordReset), usernameOrEmail));

    public async Task<Result<LoginInfo>> RequestSetPassword(string userName, string passwordResetToken, string newHashedPassword)
    {
        var result = await WithBusyButton(() => _connection.InvokeAsync<Result<LoginInfo>>(nameof(IGameHub.RequestSetPassword), userName, passwordResetToken, newHashedPassword));

        if (result.Success)
        {
            StoredPassword = newHashedPassword;
            LoginInfo = result.Contents;
            Refresh(nameof(RequestSetPassword));
        }

        return result;
    }
    
    public async Task<string?> RequestUpdateUserInfo(string hashedPassword, string email, string playerName)
    {
        if (!LoggedIn) return "Not logged in";
        
        var result = await Invoke<LoginInfo>(nameof(IGameHub.RequestUpdateUserInfo), UserToken,
            hashedPassword, playerName, email);

        if (!result.Success) 
            return CurrentSkin.Describe(result.Error);
        
        StoredPassword = hashedPassword;
        LoginInfo = result.Contents;
        Refresh(nameof(RequestUpdateUserInfo));
        return null;
    }
    
    public async Task<string?> RequestSetUserStatus(UserStatus status)
    {
        if (!LoggedIn) return "Not logged in";
        var result = await Invoke<ServerStatus>(nameof(IGameHub.RequestSetUserStatus), UserToken, status);
        return UpdateServerStatusOnSuccess(result);
    }
    
    //Membership

    public async Task<Result<string>> RequestMembershipCheckout()
    {
        if (!LoggedIn) return new Result<string> { Error = ErrorType.UserNotFound };
        return await Invoke<string>(nameof(IGameHub.RequestMembershipCheckout), UserToken);
    }

    public async Task<Result<string>> RequestMembershipPortal()
    {
        if (!LoggedIn) return new Result<string> { Error = ErrorType.UserNotFound };
        return await Invoke<string>(nameof(IGameHub.RequestMembershipPortal), UserToken);
    }

    public async Task RefreshLoginInfo()
    {
        if (!LoggedIn || !IsConnected) return;

        var result = await _connection.InvokeAsync<Result<LoginInfo>>(nameof(IGameHub.GetLoginInfo), UserToken);
        if (result is { Success: true, Contents: not null })
        {
            LoginInfo = result.Contents;
            Refresh(nameof(RefreshLoginInfo));
        }
    }
    
    //Game Management

    private static string HashGamePassword(string? password)
        => string.IsNullOrEmpty(password) ? string.Empty : Support.GetHash(password);

    public async Task<string?> RequestCreateGame(string name, string password, string? stateData = null, string? skinData = null)
    {
        if (!LoggedIn) return "Not logged in";
        
        var result = await Invoke<GameInitInfo>(nameof(IGameHub.RequestCreateGame), name, UserToken, HashGamePassword(password), stateData, skinData);
        if (result is { Success: true, Contents: not null })
        {
            var loadMessage = await LoadGame(result.Contents);
            if (loadMessage != null)
                return loadMessage.ToString();

            GameId = result.Contents.GameId;
        }
        
        return result.Success 
            ? null 
            : result.Error is ErrorType.InvalidGameEvent ? result.ErrorDetails : CurrentSkin.Describe(result.Error);
    }
    
    public async Task<string?> RequestScheduleGame(DateTimeOffset dateTime, Ruleset? ruleset, int numberOfPlayers, int maximumTurns, List<Faction> allowedFactions, bool asyncPlay)
    {
        var result = await Invoke<ServerStatus>(nameof(IGameHub.RequestScheduleGame), UserToken, dateTime, ruleset, numberOfPlayers, maximumTurns, allowedFactions, asyncPlay);
        return UpdateServerStatusOnSuccess(result);
    }
    
    public async Task<string?> RequestCancelGame(string scheduledGameId)
    {
        var result = await Invoke<ServerStatus>(nameof(IGameHub.RequestCancelGame), UserToken, scheduledGameId);
        return UpdateServerStatusOnSuccess(result);
    }

    public async Task<string?> RequestCloseGame(string gameId)
    {
        var result = await Invoke<ServerStatus>(nameof(IGameHub.RequestCloseGame), UserToken, gameId);
        return UpdateServerStatusOnSuccess(result);
    }

    private string? UpdateServerStatusOnSuccess(Result<ServerStatus> result)
    {
        if (!result.Success || result.Contents is null) 
            return CurrentSkin.Describe(result.Error);
        
        HandleUpdatedServerStatus(result.Contents);
        return null;
    }

    public async Task<string?> RequestUpdateSettings(string gameId, GameSettings settings)
    {
        if (UserToken is null) return CurrentSkin.Describe(ErrorType.UserTokenNotFound);
        
        var result = await Invoke(nameof(IGameHub.RequestUpdateSettings), UserToken, gameId, settings);
        return result.Success ? null : CurrentSkin.Describe(result.Error);
    }

    public async Task<string?> RequestJoinGame(string gameId, string password, int seat)
    {
        var result = await Invoke<GameInitInfo>(nameof(IGameHub.RequestJoinGame), UserToken, gameId, HashGamePassword(password), seat);
        if (!result.Success || result.Contents is null) 
            return CurrentSkin.Describe(result.Error);
        
        var loadMessage = await LoadGame(result.Contents);
        if (loadMessage != null)
            return loadMessage.ToString();

        GameId = result.Contents.GameId;
        return null;
    }
    
    public async Task<string?> RequestSubscribeGame(string scheduledGameId, SubscriptionType subscription)
    {
        var result = await Invoke<ServerStatus>(nameof(IGameHub.RequestSubscribeGame), UserToken, scheduledGameId, subscription);
        return UpdateServerStatusOnSuccess(result);
    }

    public async Task<string?> RequestObserveGame(string gameId, string password)
    {
        var result = await Invoke<GameInitInfo>(nameof(IGameHub.RequestObserveGame), UserToken, gameId, HashGamePassword(password));
        if (!result.Success || result.Contents is null) 
            return CurrentSkin.Describe(result.Error);
        
        var loadMessage = await LoadGame(result.Contents);
        if (loadMessage != null)
            return loadMessage.ToString();

        GameId = result.Contents.GameId;
        return null;
    }

    public async Task<string?> RequestSetOrUnsetHost(int userId)
    {
        if (!LoggedIn) return "Not logged in";
        if (!InGame) return "Not in game";
        
        return CurrentSkin.Describe((await Invoke(nameof(IGameHub.RequestSetOrUnsetHost), UserToken, GameId, userId)).Error);
    }

    public async Task<string?> RequestOpenOrCloseSeat(int seat)
    {
        if (!LoggedIn) return "Not logged in";
        if (!InGame) return "Not in game";
        
        return CurrentSkin.Describe((await Invoke(nameof(IGameHub.RequestOpenOrCloseSeat), UserToken, GameId, seat)).Error);
    }

    public void RequestReseat()
    {
        ReseatRequested = true;
        Refresh(nameof(RequestReseat));
    } 
    
    public async Task<string?> RequestLeaveGame()
    {
        var result = await Invoke<ServerStatus>(nameof(IGameHub.RequestLeaveGame), UserToken, GameId);
        return UpdateServerStatusOnSuccess(result);
    }

    public async Task<string?> RequestKick(int userId)
    {
        if (!LoggedIn) return "Not logged in";
        if (!InGame) return "Not in game";
        
        return CurrentSkin.Describe((await Invoke(nameof(IGameHub.RequestKick), UserToken, GameId, userId)).Error);
    }

    public async Task<string?> RequestLoadGame(string state, string? skin = null)
    {
        if (!LoggedIn) return "Not logged in";
        if (!InGame) return "Not in game";
        
        var result = await Invoke(nameof(IGameHub.RequestLoadGame), UserToken, GameId, state, skin);
        return result.Success 
            ? null 
            : result.Error is ErrorType.InvalidGameEvent ? result.ErrorDetails : CurrentSkin.Describe(result.Error);
    }

    public async Task<string?> RequestAssignSeats(Dictionary<int, int> assignment)
    {
        if (!LoggedIn) return "Not logged in";
        if (!InGame) return "Not in game";
        
        ReseatRequested = false;
        return CurrentSkin.Describe((await Invoke(nameof(IGameHub.RequestAssignSeats), UserToken, GameId, assignment)).Error);
    }

    public async Task<string?> RequestSetSkin(string skin)
    {
        if (!LoggedIn) return "Not logged in";
        if (!InGame) return "Not in game";
        
        var result = await Invoke(nameof(IGameHub.RequestSetSkin), UserToken, GameId, skin);
        return result.Success ? null : CurrentSkin.Describe(result.Error);
    }
        
    public async Task<string?> RequestUndo(int untilEventNr)
    {
        if (!LoggedIn) return "Not logged in";
        if (!InGame) return "Not in game";
        
        return CurrentSkin.Describe((await Invoke(nameof(IGameHub.RequestUndo), UserToken, GameId, untilEventNr)).Error);
    }

    public async Task<string?> RequestRestoreRecentlyUndone()
    {
        if (!LoggedIn) return "Not logged in";
        if (!InGame) return "Not in game";
        
        return CurrentSkin.Describe((await Invoke(nameof(IGameHub.RequestRestoreRecentlyUndone), UserToken, GameId)).Error);
    }

    public async Task<string?> RequestDismissRecentlyUndone()
    {
        if (!LoggedIn) return "Not logged in";
        if (!InGame) return "Not in game";
        
        return CurrentSkin.Describe((await Invoke(nameof(IGameHub.RequestDismissRecentlyUndone), UserToken, GameId)).Error);
    }

    public async Task<string?> SetTimer(int value)
    {
        if (!LoggedIn) return "Not logged in";
        if (!InGame) return "Not in game";
        
        return CurrentSkin.Describe((await Invoke(nameof(IGameHub.SetTimer), UserToken, GameId, value)).Error);
    }

    public async Task<string?> RequestGameEvent<T>(T gameEvent) where T : GameEvent
    {
        if (!LoggedIn) return "Not logged in";
        if (!InGame) return "Not in game";
        
        var result = await Invoke($"Request{typeof(T).Name}", UserToken, GameId, gameEvent);

        return result.Success 
            ? null 
            : result.Error is ErrorType.InvalidGameEvent ? result.ErrorDetails : CurrentSkin.Describe(result.Error);
    }

    public async Task<string?> RequestSetBotSpeed(int speed)
    {
        if (!LoggedIn) return "Not logged in";
        if (!InGame) return "Not in game";
        
        return CurrentSkin.Describe((await Invoke(nameof(IGameHub.RequestSetBotSpeed), UserToken, GameId, speed)).Error);
    }

    public async Task SendChatMessage(GameChatMessage message)
    {
        if (!LoggedIn || !InGame) return;
        
        await Invoke(nameof(IGameHub.SendChatMessage), UserToken, GameId, message);
    }

    public async Task SendGlobalChatMessage(GlobalChatMessage message)
    {
        if (!LoggedIn) return;
        
        await Invoke(nameof(IGameHub.SendGlobalChatMessage), UserToken, message);
    }

    public async Task<string> AdminUpdateMaintenance(DateTimeOffset maintenanceDate)
    {
        if (!LoggedIn) return "Not logged in";
        
        var result = await Invoke<string>(nameof(IGameHub.AdminUpdateMaintenance), UserToken, maintenanceDate);
        return result is { Success: true, Contents: not null } ? result.Contents : CurrentSkin.Describe(result.Error);
    }

    public async Task<string> AdminPersistState()
    {
        if (!LoggedIn) return "Not logged in";
        
        var result = await Invoke<string>(nameof(IGameHub.AdminPersistState), UserToken);
        return result is { Success: true, Contents: not null } ? result.Contents : CurrentSkin.Describe(result.Error);
    }

    public async Task<string> AdminRestoreState()
    {
        var result = await Invoke<string>(nameof(IGameHub.AdminRestoreState), UserToken);
        return result is { Success: true, Contents: not null } ? result.Contents : CurrentSkin.Describe(result.Error);
    }

    public async Task<string> AdminCloseGame(string gameId)
    {
        var result = await Invoke<string>(nameof(IGameHub.AdminCloseGame), UserToken, gameId);
        return result is { Success: true, Contents: not null } ? result.Contents : CurrentSkin.Describe(result.Error);
    }

    public async Task<string> AdminDownloadGame(string gameId)
    {
        var result = await Invoke<string>(nameof(IGameHub.AdminDownloadGame), UserToken, gameId);
        if (result is not { Success: true, Contents: not null })
            return CurrentSkin.Describe(result.Error);

        await Browser.Save($"savegame-{gameId}.json", result.Contents);
        return "Savegame downloaded";
    }

    public async Task<string> AdminDownloadBotDecisionGame(ErrorLogInfo error)
    {
        var result = await Invoke<string>(nameof(IGameHub.AdminDownloadBotDecisionGame), UserToken, error.Id);
        if (result is not { Success: true, Contents: not null })
            return CurrentSkin.Describe(result.Error);

        var gameId = string.IsNullOrWhiteSpace(error.GameId) ? "unknown" : error.GameId;
        await Browser.Save($"savegame-bot-error-{error.Id}-{gameId}.json", result.Contents);
        return "Bot decision savegame downloaded";
    }
    
    public async Task<string> AdminCancelGame(string scheduledGameId)
    {
        var result = await Invoke<string>(nameof(IGameHub.AdminCancelGame), UserToken, scheduledGameId);
        return result is { Success: true, Contents: not null } ? result.Contents : CurrentSkin.Describe(result.Error);
    }
    
    public async Task<string> AdminDeleteUser(int userId)
    {
        var result = await Invoke<string>(nameof(IGameHub.DeleteUser), UserToken, userId);
        return result is { Success: true, Contents: not null } ? result.Contents : CurrentSkin.Describe(result.Error);
    }

    public async Task<string> GetAdminInfo()
    {
        var result = await Invoke<AdminInfo>(nameof(IGameHub.GetAdminInfo), UserToken);
        if (result is { Success: true, Contents: not null })
        {
            AdminInfo = result.Contents;
            return "AdminInfo retrieved";
        }
        else
        {
            return CurrentSkin.Describe(result.Error);            
        }
    }

    public async Task<string> GetAdminErrorLog(DateTimeOffset? from, DateTimeOffset? to, int? gameVersion)
    {
        if (!LoggedIn) return "Not logged in";

        var result = await Invoke<ErrorLogInfo[]>(nameof(IGameHub.GetAdminErrorLog), UserToken, from, to, gameVersion);
        if (result is { Success: true, Contents: not null })
        {
            ErrorLogs = result.Contents;
            return $"Retrieved {ErrorLogs.Length} error-log entries";
        }

        return CurrentSkin.Describe(result.Error);
    }

    public async Task<string> GetAdminUsageStats(DateTimeOffset from, DateTimeOffset to, UsageGranularity granularity)
    {
        if (!LoggedIn) return "Not logged in";

        var result = await Invoke<UsageStatsInfo>(nameof(IGameHub.GetAdminUsageStats), UserToken, from, to, granularity);
        if (result is { Success: true, Contents: not null })
        {
            UsageStats = result.Contents;
            return "Usage statistics retrieved";
        }

        return CurrentSkin.Describe(result.Error);
    }

    public async Task<string> AdminDownloadUsageCsv(DateTimeOffset from, DateTimeOffset to)
    {
        if (!LoggedIn) return "Not logged in";

        var result = await Invoke<string>(nameof(IGameHub.GetAdminUsageCsv), UserToken, from, to);
        if (result is not { Success: true, Contents: not null })
            return CurrentSkin.Describe(result.Error);

        await Browser.Save($"usage-{from:yyyyMMdd}-{to.AddDays(-1):yyyyMMdd}.csv", result.Contents);
        return "Usage events downloaded";
    }

    public async Task ReportClientError(ClientErrorReport report)
    {
        if (!IsConnected)
        {
            if (Interlocked.Increment(ref _pendingClientErrorCount) <= 20)
                _pendingClientErrors.Enqueue(report);
            else
            {
                Interlocked.Decrement(ref _pendingClientErrorCount);
                Support.Log("Unable to queue client error because the pending error queue is full.");
            }
            return;
        }

        await SendClientError(report);
    }

    private async Task FlushPendingClientErrors()
    {
        while (IsConnected && _pendingClientErrors.TryDequeue(out var report))
        {
            Interlocked.Decrement(ref _pendingClientErrorCount);
            await SendClientError(report);
        }
    }

    private async Task SendClientError(ClientErrorReport report)
    {
        try
        {
            var result = await _connection.InvokeAsync<VoidResult>(
                nameof(IGameHub.ReportClientError),
                UserToken,
                report);
            if (!result.Success)
                Support.Log($"Unable to record client error: {result.Error}: {result.ErrorDetails}");
        }
        catch (Exception exception)
        {
            Support.Log($"Unable to send client error to the server: {exception}");
        }
    }

    private async Task Heartbeat()
    {
        try
        {
            if (IsConnected && LoggedIn)
            {
                await SendHeartbeatAndGetServerStatus();
                await SynchronizeGameStateIfNeeded();
            }
        }
        catch (Exception e)
        {
            Support.Log(e.ToString());
        }

        _ = Task.Delay(IGameService.HeartbeatDelay).ContinueWith(_ => Heartbeat());
    }

    private async Task SendHeartbeatAndGetServerStatus()
    {
        var scope = InGame ? GameListScope.None :
            IsAdmin ? GameListScope.All : GameListScope.Active;
        
        var result = await Invoke<ServerStatus>(nameof(IGameHub.RequestHeartbeat), UserToken, scope);
        UpdateServerStatusOnSuccess(result);
    }

    private async Task SynchronizeGameStateIfNeeded()
    {
        if (!InGame || !LoggedIn)
            return;

        var eventCount = await Invoke<int>(nameof(IGameHub.RequestGameEventCount), UserToken, GameId);
        if (!eventCount.Success)
        {
            Support.Log($"Unable to check game event count: {eventCount.Error}: {eventCount.ErrorDetails}");
            return;
        }

        var serverEventCount = eventCount.Contents;
        if (serverEventCount == Game.EventCount)
            return;

        var state = await Invoke<GameInitInfo>(nameof(IGameHub.RequestGameState), UserToken, GameId);
        if (state is { Success: true, Contents: not null })
        {
            var loadMessage = await LoadGame(state.Contents);
            if (loadMessage != null)
                Support.Log(loadMessage.ToString(CurrentSkin));
        }
        else
        {
            Support.Log($"Unable to synchronize game state: {state.Error}: {state.ErrorDetails}");
        }
    }

    private void HandleUpdatedServerStatus(ServerStatus status)
    {
        OwnGames = status.OwnGames;
        ActiveGames = status.RunningGames;
        ActiveGamesWithOpenSeats = ActiveGames.Where(g => g.CanBeJoined).ToArray();
        ActiveGamesWithoutOpenSeats = ActiveGames.Where(g => !g.CanBeJoined).ToArray();
        ScheduledGames = status.ScheduledGames;
        var usersChanged = RecentlySeenUsersChanged(status.RecentlySeenUsers);
        RecentlySeenUsers = status.RecentlySeenUsers.ToDictionary(x => x.Id, x => x);

        // In a game, only seen users are shown; re-rendering the whole game on every heartbeat is costly and makes open popovers flicker.
        if (!InGame || usersChanged)
            Refresh(nameof(HandleUpdatedServerStatus));
    }

    private bool RecentlySeenUsersChanged(LoggedInUserInfo[] users) =>
        users.Length != RecentlySeenUsers.Count ||
        users.Any(u => !RecentlySeenUsers.TryGetValue(u.Id, out var known) || known.Name != u.Name || known.Status != u.Status);

    private async Task<Message?> LoadGame(GameInitInfo initInfo)
    {
        var currentState = initInfo.CompressedGameState is { } compressedState
            ? await GameState.LoadCompressedAsync(compressedState)
            : GameState.Load(initInfo.GameState);
        var resultMessage = Game.TryLoad(currentState, initInfo.Participation, false, false, out var result);
        if (resultMessage == null)
        {
            Game = result;
            GameName = initInfo.GameName;
            await PerformPostEventTasks();
            RefreshPopovers();
        }
        else
        {
            Support.Log(resultMessage.ToString(CurrentSkin));
        }

        return resultMessage;
    }
    
    private async Task Connect()
    {
        var result = await _connection.InvokeAsync<Result<ServerInfo>>(nameof(IGameHub.Connect));
        if (result.Success)
        {
            ServerInfo = result.Contents;
        }
        else
        {
            Support.Log(result.Error);
        }
    }
    
    private async Task PerformPostEventTasks()
    {
        if (!InGame)
            return;

        var player = Player;
        if (player is null && !IsObserver)
        {
            Actions = [];
            // E.g. a game that is still awaiting players: there is no player yet, but the setup screen must be shown.
            Refresh(nameof(PerformPostEventTasks));
            return;
        }

        Status = GameStatus.DetermineStatus(Game, player, player != null);
        Actions = player is null ? [] : Game.GetApplicableEvents(player, IsHost);

        if (player != null)
        {
            await TurnAlert();
            await PlaySoundsForMilestones();
            await Browser.RemoveFocusFromButtons();

            if (Game.CurrentMainPhase == MainPhase.Bidding)
                ResetAutoPassThreshold();
        }

        Refresh(nameof(PerformPostEventTasks));
    }
    private void ResetAutoPassThreshold()
    {
        if (!InGame) return;
        
        if (Game.RecentMilestones.Contains(Milestone.AuctionWon) && (!KeepAutoPassSetting || Game.CurrentPhase == Phase.BiddingReport)) AutoPass = false;
    }

    private bool _itAlreadyWasMyTurn;

    private async Task TurnAlert()
    {
        if (Status is null || Player is null || Game is null) return;

        if (_itAlreadyWasMyTurn)
        {
            _itAlreadyWasMyTurn = !Status.WaitingForOthers(Player, IsHost);
        }
        else if (!Status.WaitingForOthers(Player, IsHost) && Game.CurrentMainPhase != MainPhase.Battle)
        {
            _itAlreadyWasMyTurn = true;
            await Browser.PlaySound(CurrentSkin.Sound_YourTurn_URL, CurrentEffectVolume);
        }
    }

    private async Task PlaySoundsForMilestones()
    {
        if (!InGame) return;
        
        foreach (var m in Game.RecentMilestones) 
            await Browser.PlaySound(CurrentSkin.GetSound(m), CurrentEffectVolume);
    }

    private async Task OnReconnected(string? _)
    {
        await RequestReconnectGame();
        await FlushPendingClientErrors();
    }

    private Task OnDisconnected(Exception? arg)
    {
        Refresh(nameof(OnDisconnected));
        return Task.CompletedTask;
    }
    
    private async Task RequestReconnectGame()
    {
        var result = await _connection.InvokeAsync<Result<GameInitInfo>>(nameof(IGameHub.RequestReconnectGame), UserToken, GameId);
        if (result is { Success: true, Contents: not null })
        {
            var loadMessage = await LoadGame(result.Contents);
            if (loadMessage != null)
                return;

            GameId = result.Contents.GameId;
            Refresh(nameof(RequestReconnectGame));
        }
    }

    private async Task<Result<VoidContents>> Invoke(string hubMethod, params object?[] args) =>
        await Invoke<VoidContents>(hubMethod, args);
 
    private async Task<T> WithBusyButton<T>(Func<Task<T>> action)
    {
        var token = Browser.BeginBusy();
        try
        {
            return await action();
        }
        finally
        {
            Browser.EndBusy(token);
        }
    }

    private async Task<Result<T>> Invoke<T>(string hubMethod, params object?[] args) =>
        hubMethod is nameof(IGameHub.RequestHeartbeat) or nameof(IGameHub.RequestUpdateSettings) or nameof(IGameHub.RequestGameEventCount)
            ? await InvokeHub<T>(hubMethod, args)
            : await WithBusyButton(() => InvokeHub<T>(hubMethod, args));

    private async Task<Result<T>> InvokeHub<T>(string hubMethod, params object?[] args)
    {
        if (!IsConnected)
            return ConnectionUnavailable<T>();

        try
        {
            var result = await InvokeHubCore<T>(hubMethod, args);

            if (result is { Success: false, Error: ErrorType.UserNotFound } && StoredPassword != null && UserName != null)
            {
                if ((await RequestLogin(UserName, StoredPassword)).Success)
                {
                    result = await InvokeHubCore<T>(hubMethod, args);
                }
            }

            return result;
        }
        catch (InvalidOperationException) when (!IsConnected)
        {
            return ConnectionUnavailable<T>();
        }
        catch (WebSocketException)
        {
            return ConnectionUnavailable<T>();
        }
        catch (HttpRequestException)
        {
            return ConnectionUnavailable<T>();
        }
        catch (HubException exception) when (
            exception.Message.StartsWith("The server closed the connection with the following error: ", StringComparison.Ordinal) &&
            exception.Message.EndsWith("OperationCanceledException: Client hasn't sent a message/ping within the configured ClientTimeoutInterval.", StringComparison.Ordinal))
        {
            return ConnectionUnavailable<T>();
        }
    }

    private async Task<Result<T>> InvokeHubCore<T>(string hubMethod, object?[] args)
    {
        return args.Length switch
        {
            0 => await _connection.InvokeAsync<Result<T>>(hubMethod),
            1 => await _connection.InvokeAsync<Result<T>>(hubMethod, args[0]),
            2 => await _connection.InvokeAsync<Result<T>>(hubMethod, args[0], args[1]),
            3 => await _connection.InvokeAsync<Result<T>>(hubMethod, args[0], args[1], args[2]),
            4 => await _connection.InvokeAsync<Result<T>>(hubMethod, args[0], args[1], args[2], args[3]),
            5 => await _connection.InvokeAsync<Result<T>>(hubMethod, args[0], args[1], args[2], args[3], args[4]),
            6 => await _connection.InvokeAsync<Result<T>>(hubMethod, args[0], args[1], args[2], args[3], args[4], args[5]),
            7 => await _connection.InvokeAsync<Result<T>>(hubMethod, args[0], args[1], args[2], args[3], args[4], args[5], args[6]),
            _ => throw new ArgumentException("Too many arguments")
        };
    }

    private static Result<T> ConnectionUnavailable<T>() =>
        new() { Error = ErrorType.ConnectionUnavailable };

    private UserStatus GetUserStatus(int? userId) =>
        userId != null && RecentlySeenUsers.TryGetValue(userId.Value, out var user) ? user.Status : Shared.UserStatus.None;
}