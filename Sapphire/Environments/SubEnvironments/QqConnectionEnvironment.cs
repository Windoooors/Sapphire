namespace Sapphire.Environments.SubEnvironments;

public record QqConnectionEnvironment
{
    public string AppId { get; init; } = "";
    public string ClientSecret { get; init; } = "";
}