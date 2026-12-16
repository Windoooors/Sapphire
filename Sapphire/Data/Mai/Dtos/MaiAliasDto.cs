namespace Sapphire.Data.Mai.Dtos;

public record MaiAliasDto
{
    public int AliasId { get; init; }

    public string? CreatorUserId { get; init; }
    public required string Alias { get; init; }
    public required MaiSongDto Song { get; init; }
}