using FinanceFlow.Domain.Transactions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinanceFlow.Infrastructure.Persistence.Configurations;

/// <summary>
/// Maps <see cref="Transaction"/> to the <c>transactions</c> table.
/// </summary>
internal sealed class TransactionConfiguration : IEntityTypeConfiguration<Transaction>
{
    public void Configure(EntityTypeBuilder<Transaction> builder)
    {
        builder.ToTable("transactions");

        builder.HasKey(transaction => transaction.Id)
            .HasName("pk_transactions");

        builder.Property(transaction => transaction.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(transaction => transaction.Description)
            .HasColumnName("description")
            .HasMaxLength(Transaction.DescriptionMaxLength)
            .IsRequired();

        builder.Property(transaction => transaction.Amount)
            .HasColumnName("amount")
            .HasPrecision(18, Transaction.AmountMaxDecimalPlaces)
            .IsRequired();

        builder.Property(transaction => transaction.Currency)
            .HasColumnName("currency")
            .HasMaxLength(Transaction.CurrencyCodeLength)
            .IsFixedLength()
            .IsRequired();

        builder.Property(transaction => transaction.TransactionDate)
            .HasColumnName("transaction_date")
            .IsRequired();

        builder.Property(transaction => transaction.Category)
            .HasColumnName("category")
            .HasMaxLength(Transaction.CategoryMaxLength);

        builder.Property(transaction => transaction.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.HasIndex(transaction => transaction.TransactionDate)
            .HasDatabaseName("ix_transactions_transaction_date");
    }
}
