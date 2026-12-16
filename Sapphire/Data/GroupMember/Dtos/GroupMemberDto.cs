using System.ComponentModel.DataAnnotations;

namespace Sapphire.Data.GroupMember.Dtos;

public class GroupMemberDto
{
    public int MemberId { get; init; }

    [MaxLength(256)] public required string GroupOpenId { get; init; }

    [MaxLength(256)] public required string UserOpenId { get; init; }

    [MaxLength(256)] public required string GroupMemberOpenId { get; set; }

    [MaxLength(256)] public required string GroupNickname { get; set; }

    public bool IsInGroup { get; set; } = true;

    public bool IsPaired { get; set; }
}