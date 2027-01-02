# Treachery.online

Welcome to treachery.online!

# Quick overview of the software
When someone visits https://treachery.online, the client software (found in namespace treachery.online.Client, written in Blazor/C#) is downloaded to the browser as a "Blazor WebAssembly binary" and executed in the browser in a single page application. Both the user interface and the game itself, with its state and rules, are executed on the client side. 

When someone starts a new game, it is hosted on the webserver (found in namespace treachery.online.Server, written in C#), which is a SignalR hub. All connected players communicate with that hub.

Namespace treachery.online.Shared, written in C#, contains the "core" of the game, the most important class being Game (divided into). The Game class contains all the logic of the game: the rules and the current state of the Game.

## GF9 Second Edition

Game setup includes a Second Edition ruleset for the six base factions. It combines the former Basic and Advanced rules into one ruleset and applies the Second Edition rule changes automatically. Classic Spice Dialing is an optional combat variant within Second Edition: it uses Advanced force support instead of the spice bonus, while retaining the other Second Edition rules. The two combat modes cannot be selected together.

Second Edition selects the bundled Second Edition board when using the stock board and uses its location names in game text. Its rim aligns with the First Edition board, and faction markers are drawn by the game rather than printed on the board. Custom maps stay in place. A skin can provide `SecondEditionMap_URL`, `SecondEditionTerritoryName_STR`, `SecondEditionTreacheryCardName_STR`, `SecondEditionTreacheryCardType_STR`, and `SecondEditionTreacheryCardImage_URL` overrides without changing First Edition. Cards without matching Second Edition artwork continue to use the skin's existing images.

## Bot stall recovery

A server-hosted worker schedules bot actions and checks loaded games for bots
whose turn is waiting without activity or a bot attempt for at least 12 seconds.
This includes bidding, shipment/movement sequences and simultaneous player
decisions. It retries the existing bot action logic, at most once every 12
seconds while stalled, without changing bot speed. Paused bots, games waiting
only for humans, and games already processing an action are left alone. Bots
only advance host-controlled phases when the existing bot-as-host rules allow
it. Each background operation uses a fresh service scope and broadcasts through
SignalR's hub context rather than a request-scoped hub. Clients compare their
event count with the server on each heartbeat and reload authoritative state if
an event broadcast was missed.

The `TestBots` simulations log the path to a JSON savegame under
`TestResults\BotSimulation` in the test working directory when a bot first
reports an error in a game or the simulation fails. A `.txt` file with the same
name lists the turn, phase and the reported errors or failure.

## Game database storage and deployment

Running and archived games store their state and participation JSON as UTF-8,
gzip-compressed SQLite BLOBs. Compression is transparent to the application;
downloaded savegames and SignalR messages still use the existing JSON format.
Game metadata, users and scheduled games retain their existing storage format.

For end-of-game savegame emails, set `GameEndEmailUsername`, `GameEndEmailPassword`,
`GameEndEmailFrom`, and `GameEndEmailTo` in the deployed server's configuration.
`GameEndEmailHost` selects the SMTP relay (default: `smtp.strato.com`). If email
stops arriving, check the server logs for missing settings or SMTP submission
errors. SMTP acceptance does not guarantee inbox delivery.

On startup, the server applies EF Core schema migrations and then converts legacy
TEXT payloads before accepting requests or restoring games. Conversion preserves
game IDs, event histories, participation and metadata. Each game's two payloads
are committed together; completed rows are skipped if startup is interrupted.
Migration failures are logged and prevent startup rather than serving partially
migrated games. The first startup may take longer for a large database.
Saved-game rows with a null or empty game ID cannot be restored. Startup logs
how many such rows it skips and leaves them in the database for recovery.

Before upgrading, stop the old application and take a consistent SQLite backup
(including any uncheckpointed WAL data). Allow sufficient free disk space for
SQLite's schema migration, which rebuilds the game tables. Do not run old and new
application versions against the same database. Rolling back to a version that
expects TEXT requires restoring the pre-upgrade backup.

SQLite reuses pages freed by compression but does not normally shrink the
database file. After a successful upgrade, an administrator can run `VACUUM;`
against the configured database during a maintenance window with the application
stopped, a backup available and sufficient free disk space. Compaction is not
performed automatically at startup.

# GameEvents
Each action a player can do in the game, like selecting a traitor or finalizing a battle plan, is a specific subclass of GameEvent. When a player for example selects a traitor and presses "Ok", the flow of events is as follows:
1. The player client constructs a TraitorSelected object (a subclass of GameEvent)
2. The clients sends a request to execute this event to the server
3. The server checks if the event if valid by executing it against its local Game object
4. In case the event is valid, a request to handle the event is sent to all clients (including to the client that initiated the event)
5. The event is executed against each client's local Game object
6. The event has now been executed and all clients are in sync!

# User Interface
Namespace treachery.online.Client holds the UI of the application. It is a Blazor Webassembly app running in the Browser. It is basically a view on the client's local Game object and changes with it. 

Account creation and profile updates are validated on the server before saving: usernames and player names must contain 4-40 characters after trimming, email addresses must be valid bare addresses no longer than 254 characters, and password hashes must be 64 hexadecimal characters (SHA-256). An empty password on a profile update retains the current password. Game names are limited to 128 characters and game password hashes are optional, but otherwise use the same SHA-256 format. Existing oversized player names must be corrected before creating, scheduling, joining, or observing a new game. The profile editor displays rejected updates without discarding the entered values. SQLite does not enforce the model's string-length annotations; these checks are explicit at the hub entry points. Serialized game state and participation remain uncapped by these short-field limits.

Client error reporting excludes JavaScript failures originating from browser-extension scripts, using the script filename or, when unavailable, the first stack frame. Application errors remain reportable even when an extension appears later in the stack. Expected media-fetch aborts are also excluded.
Generic `Script error.` reports are excluded only when they have no stack trace,
script filename, line or column. Reports with diagnostic details are retained.

When SignalR closes a connection because client pings timed out, in-flight game
requests return the existing connection-unavailable message instead of raising an
unhandled Blazor error. Automatic reconnect reloads authoritative game state;
failed actions are not automatically replayed. Other hub errors remain reportable.

Automatic browser translation is disabled with `translate="no"` and Google's
`notranslate` metadata. This keeps translation scripts from rewriting Blazor's
DOM and avoids recursive stack overflows in Chrome's injected translation code.
Application JavaScript errors, including stack overflows, remain reportable.

When playing a game, the UI is divided into 3 sections: the Map, an Actions section showing the GameEvents that can be executed by the player based on the local Game state and an Information-section, containing what is behing the player shield and the Log. An Observer has the same sections, except for the Actions section.

Hosts can open their own faction's player panel and use **Give spice** to give
themselves spice from the bank. Self-gifts automatically use the bank; negative
amounts return spice to it. For other factions, select the host-only bank checkbox.

On phones, tap the Game controls handle or swipe it up/down to open/close the
controls. When an action is due and the controls are hidden, the handle shows
the turn indicator. Controls stay above battle wheels, and the map is aligned
below the menu to leave more room for the log. Map tokens animate when arriving,
departing or moving; reduced-motion preferences disable these transitions.
Battle plans seen early through prescience are marked with an Atreides-green shroud until both
plans are revealed.
Voice can be used or passed for the current battle; passing does not spend a
Bene Gesserit Nexus card.
