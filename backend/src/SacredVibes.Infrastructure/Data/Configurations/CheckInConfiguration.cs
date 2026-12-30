using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SacredVibes.Domain.Entities;

namespace SacredVibes.Infrastructure.Data.Configurations;

public class VisitConfiguration : IEntityTypeConfiguration<Visit>
{
    public void Configure(EntityTypeBuilder<Visit> builder)
    {
        builder.ToTable("visits");
        builder.HasKey(v => v.Id);
        builder.Property(v => v.Status).HasConversion<int>();
        builder.Property(v => v.CheckedInBy).HasMaxLength(300);
        builder.Property(v => v.CompletedBy).HasMaxLength(300);
        builder.Property(v => v.NoShowBy).HasMaxLength(300);
        builder.HasIndex(v => v.BookingId).IsUnique();
        builder.HasOne(v => v.Booking).WithOne().HasForeignKey<Visit>(v => v.BookingId);
    }
}

public class CheckoutConfiguration : IEntityTypeConfiguration<Checkout>
{
    public void Configure(EntityTypeBuilder<Checkout> builder)
    {
        builder.ToTable("checkouts");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.PaymentStatus).HasConversion<int>();
        builder.HasIndex(c => c.VisitId).IsUnique();
        builder.HasOne(c => c.Visit).WithOne(v => v.Checkout).HasForeignKey<Checkout>(c => c.VisitId);
    }
}

public class CheckoutLineConfiguration : IEntityTypeConfiguration<CheckoutLine>
{
    public void Configure(EntityTypeBuilder<CheckoutLine> builder)
    {
        builder.ToTable("checkout_lines");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Description).IsRequired().HasMaxLength(500);
        builder.Property(l => l.Kind).HasConversion<int>();
        builder.HasOne(l => l.Checkout).WithMany(c => c.Lines).HasForeignKey(l => l.CheckoutId);
    }
}

public class PaymentAttemptConfiguration : IEntityTypeConfiguration<PaymentAttempt>
{
    public void Configure(EntityTypeBuilder<PaymentAttempt> builder)
    {
        builder.ToTable("payment_attempts");
        builder.HasKey(p => p.Id);
        builder.Property(p => p.Method).HasConversion<int>();
        builder.Property(p => p.OtherType).HasConversion<int>();
        builder.Property(p => p.Status).HasConversion<int>();
        builder.Property(p => p.IdempotencyKey).IsRequired().HasMaxLength(100);
        builder.Property(p => p.ExternalReference).IsRequired().HasMaxLength(100);
        builder.Property(p => p.SquarePaymentId).HasMaxLength(100);
        builder.Property(p => p.SquareTerminalCheckoutId).HasMaxLength(100);
        builder.Property(p => p.FailureCode).HasMaxLength(100);
        builder.Property(p => p.CardBrand).HasMaxLength(30);
        builder.Property(p => p.CardLastFour).HasMaxLength(4);
        builder.HasIndex(p => p.IdempotencyKey).IsUnique();
        builder.HasIndex(p => p.ExternalReference).IsUnique();
        builder.HasIndex(p => p.SquarePaymentId);
        // A checkout can only have one attempt in flight (Created/Pending/Unknown) at a time.
        builder.HasIndex(p => p.CheckoutId)
            .IsUnique()
            .HasFilter("\"Status\" IN (0, 1, 5)")
            .HasDatabaseName("ix_payment_attempts_one_in_flight_per_checkout");
        builder.HasOne(p => p.Checkout).WithMany(c => c.PaymentAttempts).HasForeignKey(p => p.CheckoutId);
    }
}

public class RefundConfiguration : IEntityTypeConfiguration<Refund>
{
    public void Configure(EntityTypeBuilder<Refund> builder)
    {
        builder.ToTable("refunds");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Status).HasConversion<int>();
        builder.Property(r => r.IdempotencyKey).IsRequired().HasMaxLength(100);
        builder.Property(r => r.Reason).HasMaxLength(500);
        builder.Property(r => r.SquareRefundId).HasMaxLength(100);
        builder.HasIndex(r => r.IdempotencyKey).IsUnique();
        builder.HasOne(r => r.PaymentAttempt).WithMany(p => p.Refunds).HasForeignKey(r => r.PaymentAttemptId);
    }
}

public class SquareCheckInSettingsConfiguration : IEntityTypeConfiguration<SquareCheckInSettings>
{
    public void Configure(EntityTypeBuilder<SquareCheckInSettings> builder)
    {
        builder.ToTable("square_check_in_settings");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.TerminalDeviceId).HasMaxLength(100);
    }
}
