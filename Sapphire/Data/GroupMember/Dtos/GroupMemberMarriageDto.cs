using System.ComponentModel.DataAnnotations;

namespace Sapphire.Data.GroupMember.Dtos;

public class GroupMemberMarriageDto
{
    public int MarriageId { get; init; }

    [MaxLength(256)]
    public required string GroupId { get; init; }

    [MaxLength(256)]
    public required string UserId { get; init; }

    [MaxLength(256)]
    public required string PartnerId { get; init; }

    public DateTime MarriedAt { get; init; }
}
