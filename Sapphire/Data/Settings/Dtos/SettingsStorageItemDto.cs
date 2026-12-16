using System.ComponentModel.DataAnnotations;

namespace Sapphire.Data.Settings.Dtos;

public record SettingsStorageItemDto
{
    public bool IsGroup { get; init; }
    [MaxLength(256)] 
    public required string ChatId { get; init; }

    [MaxLength(128)] public required string Identifier { get; init; }

    public bool Value { get; set; }
}