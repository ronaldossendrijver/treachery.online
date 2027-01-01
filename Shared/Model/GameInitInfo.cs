namespace Treachery.Shared;

public class GameInitInfo
{
    public const string CompressedStateQueryParameter = "compressedGameState";

    public string GameId { get; init; } = string.Empty;
    public string GameState { get; init; } = string.Empty;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public byte[]? CompressedGameState { get; init; }
    public string GameName { get; init; } = string.Empty;
    public Participation Participation { get; init; } = new();
}