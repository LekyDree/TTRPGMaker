using Microsoft.EntityFrameworkCore;
using TTRPGMaker.Domain;

namespace TTRPGMaker.Data;

/// <summary>
/// The application's EF Core database context - the entry point for all
/// queries and changes. Each <see cref="DbSet{TEntity}"/> below corresponds
/// to one table from our schema design.
/// </summary>
public class TTRPGMakerDbContext : DbContext
{
    public TTRPGMakerDbContext(DbContextOptions<TTRPGMakerDbContext> options) : base(options)
    {
    }

    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<Package> Packages => Set<Package>();

    public DbSet<AbilityDefinition> AbilityDefinitions => Set<AbilityDefinition>();
    public DbSet<AttributeDefinition> AttributeDefinitions => Set<AttributeDefinition>();
    public DbSet<EnumOption> EnumOptions => Set<EnumOption>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<AbilityDefinitionTag> AbilityDefinitionTags => Set<AbilityDefinitionTag>();

    public DbSet<DefaultCharacter> DefaultCharacters => Set<DefaultCharacter>();
    public DbSet<DefaultCharacterCategory> DefaultCharacterCategories => Set<DefaultCharacterCategory>();
    public DbSet<DefaultCharacterAbility> DefaultCharacterAbilities => Set<DefaultCharacterAbility>();

    public DbSet<Character> Characters => Set<Character>();
    public DbSet<CharacterCategory> CharacterCategories => Set<CharacterCategory>();
    public DbSet<CharacterShare> CharacterShares => Set<CharacterShare>();

    public DbSet<AbilityInstance> AbilityInstances => Set<AbilityInstance>();
    public DbSet<AttributeInstance> AttributeInstances => Set<AttributeInstance>();
    public DbSet<EnumInstanceOption> EnumInstanceOptions => Set<EnumInstanceOption>();
    public DbSet<AttributeDependency> AttributeDependencies => Set<AttributeDependency>();

    public DbSet<Posting> Postings => Set<Posting>();
    public DbSet<PostingVersion> PostingVersions => Set<PostingVersion>();
    public DbSet<PostingLike> PostingLikes => Set<PostingLike>();
    public DbSet<PostingDownload> PostingDownloads => Set<PostingDownload>();
    public DbSet<PostingCollaborator> PostingCollaborators => Set<PostingCollaborator>();
    public DbSet<PostingCredit> PostingCredits => Set<PostingCredit>();
    public DbSet<PostingLineage> PostingLineages => Set<PostingLineage>();
    public DbSet<PostingTag> PostingTags => Set<PostingTag>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<Comment> Comments => Set<Comment>();
    public DbSet<CommentLike> CommentLikes => Set<CommentLike>();
    public DbSet<NotificationTimer> NotificationTimers => Set<NotificationTimer>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<Appeal> Appeals => Set<Appeal>();
    public DbSet<Suspension> Suspensions => Set<Suspension>();
    public DbSet<ModerationAction> ModerationActions => Set<ModerationAction>();

    public DbSet<Group> Groups => Set<Group>();
    public DbSet<GroupMember> GroupMembers => Set<GroupMember>();
    public DbSet<PlayerRole> PlayerRoles => Set<PlayerRole>();
    public DbSet<GroupInvite> GroupInvites => Set<GroupInvite>();
    public DbSet<GroupInviteCode> GroupInviteCodes => Set<GroupInviteCode>();
    public DbSet<PlayerSelection> PlayerSelections => Set<PlayerSelection>();
    public DbSet<PlayerSelectionRole> PlayerSelectionRoles => Set<PlayerSelectionRole>();
    public DbSet<PlayerSelectionPlayer> PlayerSelectionPlayers => Set<PlayerSelectionPlayer>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // Finds every IEntityTypeConfiguration<T> class in this assembly
        // (everything in the Configurations/ folder) and applies it. This
        // means adding a new entity is just: add the class, add a
        // configuration class, add a DbSet above - no need to touch this
        // method itself.
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TTRPGMakerDbContext).Assembly);
    }

    /// <summary>
    /// Automatically updates <see cref="IHasUpdatedAt.UpdatedAt"/> to the
    /// current time for any modified entity that tracks it, so callers
    /// don't need to remember to set it themselves on every update.
    /// </summary>
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        UpdateTimestamps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        UpdateTimestamps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void UpdateTimestamps()
    {
        var now = DateTimeOffset.UtcNow;

        foreach (var entry in ChangeTracker.Entries<IHasUpdatedAt>())
        {
            if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = now;
            }
        }
    }
}
