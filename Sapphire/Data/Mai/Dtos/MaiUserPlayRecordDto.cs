using System.ComponentModel.DataAnnotations;

namespace Sapphire.Data.Mai.Dtos;

public record MaiUserPlayRecordDto
{
    [MaxLength(256)]
    public required string UserId { get; init; }

    public byte[]? Data { get; set; } = [];
}
