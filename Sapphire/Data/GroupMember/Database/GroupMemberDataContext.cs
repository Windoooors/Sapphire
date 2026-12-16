using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Sapphire.Data.GroupMember.Dtos;
using Sapphire.Environments;

namespace Sapphire.Data.GroupMember.Database;

public class GroupMemberDataContextFactory : IDesignTimeDbContextFactory<GroupMemberDataContext>
{
    public GroupMemberDataContext CreateDbContext(string[] args)
    {
        return new GroupMemberDataContext();
    }
}

public class GroupMemberDataContext : DbContext
{
    public DbSet<GroupMemberAliasDto> GroupMemberAliases { get; set; }
    public DbSet<GroupMemberDto> GroupMembers { get; set; }
    public DbSet<GroupMemberMarriageDto> GroupMemberMarriages { get; set; }
    public DbSet<UserDto> Users { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        var aliasEntityBuilder = modelBuilder.Entity<GroupMemberAliasDto>();
        aliasEntityBuilder.HasKey(x => x.MemberAliasId);

        var memberEntityBuilder = modelBuilder.Entity<GroupMemberDto>();
        memberEntityBuilder.HasKey(x => x.MemberId);
        memberEntityBuilder.HasIndex(x => new { x.GroupOpenId, x.UserOpenId }).IsUnique();
        memberEntityBuilder.Property(x => x.IsInGroup).HasDefaultValue(true);
        memberEntityBuilder.Property(x => x.IsPaired).HasDefaultValue(false);

        var marriageEntityBuilder = modelBuilder.Entity<GroupMemberMarriageDto>();
        marriageEntityBuilder.HasKey(x => x.MarriageId);

        var userEntityBuilder = modelBuilder.Entity<UserDto>();
        userEntityBuilder.HasKey(x => x.UserId);
        userEntityBuilder.HasIndex(x => x.UserOpenId).IsUnique();
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseNpgsql(SpEnvironmentHandler.Environment.Database.SqlConnectionString);
    }
}