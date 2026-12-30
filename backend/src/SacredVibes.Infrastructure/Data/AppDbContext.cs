using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SacredVibes.Domain.Entities;

namespace SacredVibes.Infrastructure.Data;

public class AppDbContext : IdentityDbContext<ApplicationUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    // Brand / Site
    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<Page> Pages => Set<Page>();

    // Blog
    public DbSet<BlogPost> BlogPosts => Set<BlogPost>();
    public DbSet<BlogCategory> BlogCategories => Set<BlogCategory>();
    public DbSet<BlogTag> BlogTags => Set<BlogTag>();
    public DbSet<BlogPostCategory> BlogPostCategories => Set<BlogPostCategory>();
    public DbSet<BlogPostTag> BlogPostTags => Set<BlogPostTag>();

    // Assets & Gallery
    public DbSet<Asset> Assets => Set<Asset>();
    public DbSet<Gallery> Galleries => Set<Gallery>();
    public DbSet<GalleryAsset> GalleryAssets => Set<GalleryAsset>();

    // Subscribers & Imports
    public DbSet<Subscriber> Subscribers => Set<Subscriber>();
    public DbSet<SubscriberTag> SubscriberTags => Set<SubscriberTag>();
    public DbSet<SubscriberTagMap> SubscriberTagMaps => Set<SubscriberTagMap>();
    public DbSet<ImportJob> ImportJobs => Set<ImportJob>();
    public DbSet<ImportJobItem> ImportJobItems => Set<ImportJobItem>();

    // Leads
    public DbSet<Lead> Leads => Set<Lead>();

    // Newsletters
    public DbSet<NewsletterTemplate> NewsletterTemplates => Set<NewsletterTemplate>();
    public DbSet<Newsletter> Newsletters => Set<Newsletter>();
    public DbSet<NewsletterRecipientLog> NewsletterRecipientLogs => Set<NewsletterRecipientLog>();

    // Proposals
    public DbSet<Proposal> Proposals => Set<Proposal>();
    public DbSet<ProposalLineItem> ProposalLineItems => Set<ProposalLineItem>();

    // Services & Events
    public DbSet<ServiceOffering> ServiceOfferings => Set<ServiceOffering>();
    public DbSet<EventOffering> EventOfferings => Set<EventOffering>();

    // Bookings & Payments
    public DbSet<Booking> Bookings => Set<Booking>();
    public DbSet<PaymentRecord> PaymentRecords => Set<PaymentRecord>();

    // Check In / Out
    public DbSet<Visit> Visits => Set<Visit>();
    public DbSet<Checkout> Checkouts => Set<Checkout>();
    public DbSet<CheckoutLine> CheckoutLines => Set<CheckoutLine>();
    public DbSet<PaymentAttempt> PaymentAttempts => Set<PaymentAttempt>();
    public DbSet<Refund> Refunds => Set<Refund>();
    public DbSet<SquareCheckInSettings> SquareCheckInSettings => Set<SquareCheckInSettings>();

    // Digital Studio
    public DbSet<StudioContent> StudioContent => Set<StudioContent>();
    public DbSet<MemberSubscription> MemberSubscriptions => Set<MemberSubscription>();

    // Projects
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<ProjectImage> ProjectImages => Set<ProjectImage>();
    public DbSet<ProjectTrack> ProjectTracks => Set<ProjectTrack>();

    // System
    public DbSet<IntegrationSetting> IntegrationSettings => Set<IntegrationSetting>();
    public DbSet<WebhookEvent> WebhookEvents => Set<WebhookEvent>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);

        // Default schema and soft-delete global filter
        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            if (typeof(BaseEntity).IsAssignableFrom(entityType.ClrType))
            {
                var parameter = System.Linq.Expressions.Expression.Parameter(entityType.ClrType, "e");
                var isDeletedProperty = System.Linq.Expressions.Expression.Property(parameter, nameof(BaseEntity.IsDeleted));
                var compareFalse = System.Linq.Expressions.Expression.Equal(
                    isDeletedProperty,
                    System.Linq.Expressions.Expression.Constant(false)
                );

                builder.Entity(entityType.ClrType)
                    .HasQueryFilter(
                        System.Linq.Expressions.Expression.Lambda(
                            compareFalse,
                            parameter
                        )
                    );
            }
        }
    }

    public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries<BaseEntity>())
        {
            switch (entry.State)
            {
                case EntityState.Added:
                    entry.Entity.CreatedAt = now;
                    entry.Entity.UpdatedAt = now;
                    break;
                case EntityState.Modified:
                    entry.Entity.UpdatedAt = now;
                    break;
            }
        }
        return await base.SaveChangesAsync(ct);
    }
}
