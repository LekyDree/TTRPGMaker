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
    public DbSet<PackageLineage> PackageLineages => Set<PackageLineage>();
    public DbSet<PackagePosting> PackagePostings => Set<PackagePosting>();
    public DbSet<PackageLike> PackageLikes => Set<PackageLike>();

    public DbSet<AbilityDefinition> AbilityDefinitions => Set<AbilityDefinition>();
    public DbSet<AttributeDefinition> AttributeDefinitions => Set<AttributeDefinition>();
    public DbSet<EnumOption> EnumOptions => Set<EnumOption>();
    public DbSet<Tag> Tags => Set<Tag>();
    public DbSet<AbilityDefinitionTag> AbilityDefinitionTags => Set<AbilityDefinitionTag>();
    public DbSet<AbilityLineage> AbilityLineages => Set<AbilityLineage>();
    public DbSet<AbilityPosting> AbilityPostings => Set<AbilityPosting>();
    public DbSet<AbilityLike> AbilityLikes => Set<AbilityLike>();

    public DbSet<DefaultCharacter> DefaultCharacters => Set<DefaultCharacter>();
    public DbSet<DefaultCharacterCategory> DefaultCharacterCategories => Set<DefaultCharacterCategory>();
    public DbSet<DefaultCharacterAbility> DefaultCharacterAbilities => Set<DefaultCharacterAbility>();

    public DbSet<Character> Characters => Set<Character>();
    public DbSet<CharacterCategory> CharacterCategories => Set<CharacterCategory>();
    public DbSet<CharacterShare> CharacterShares => Set<CharacterShare>();
    public DbSet<CharacterLineage> CharacterLineages => Set<CharacterLineage>();
    public DbSet<CharacterPosting> CharacterPostings => Set<CharacterPosting>();
    public DbSet<CharacterLike> CharacterLikes => Set<CharacterLike>();

    public DbSet<AbilityInstance> AbilityInstances => Set<AbilityInstance>();
    public DbSet<AttributeInstance> AttributeInstances => Set<AttributeInstance>();
    public DbSet<EnumInstanceOption> EnumInstanceOptions => Set<EnumInstanceOption>();
    public DbSet<AttributeDependency> AttributeDependencies => Set<AttributeDependency>();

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
