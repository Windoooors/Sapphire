using System.ComponentModel.DataAnnotations;

namespace Sapphire.Data.GroupMember.Dtos;

public class UserDto
{
    public int UserId { get; init; }

    [MaxLength(256)]
    public required string UserOpenId { get; init; }

    [MaxLength(256)]
    public required string UserName { get; set; }

    [MaxLength(512)]
    public required string UserAvatar { get; set; }
}
