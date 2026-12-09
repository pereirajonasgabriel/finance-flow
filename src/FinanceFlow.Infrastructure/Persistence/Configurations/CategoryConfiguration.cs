using FinanceFlow.Domain.Categories;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace FinanceFlow.Infrastructure.Persistence.Configurations;

/// <summary>
/// Maps <see cref="Category"/> to the <c>categories</c> table.
/// </summary>
internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    /// <summary>Unique index on the name; its collation makes it case-insensitive.</summary>
    public const string NameUniqueIndex = "ux_categories_name";

    public void Configure(EntityTypeBuilder<Category> builder)
    {
        builder.ToTable("categories");

        builder.HasKey(category => category.Id)
            .HasName("pk_categories");

        builder.Property(category => category.Id)
            .HasColumnName("id")
            .ValueGeneratedNever();

        builder.Property(category => category.Name)
            .HasColumnName("name")
            .HasMaxLength(Category.NameMaxLength)
            .UseCollation(FinanceFlowDbContext.CaseInsensitiveCollation)
            .IsRequired();

        builder.Property(category => category.CreatedAt)
            .HasColumnName("created_at")
            .IsRequired();

        builder.HasIndex(category => category.Name)
            .IsUnique()
            .HasDatabaseName(NameUniqueIndex);
    }
}
