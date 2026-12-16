using System.ComponentModel.DataAnnotations;

namespace Sapphire.Data.GroupMember.Dtos;

public record GroupMemberAliasDto
{
    public int MemberAliasId { get; init; }

    [MaxLength(256)]
    public required string Alias { get; init; }

    [MaxLength(256)]
    public required string UserId { get; init; }

    [MaxLength(256)]
    public required string GroupId { get; init; }
}
