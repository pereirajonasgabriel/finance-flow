using FinanceFlow.Domain;
using FinanceFlow.Domain.Categories;

namespace FinanceFlow.UnitTests.Domain;

public class CategoryTests
{
    private static readonly DateTimeOffset CreatedAt = new(2026, 12, 9, 10, 30, 0, TimeSpan.FromHours(-3));

    [Fact]
    public void Create_WithValidName_SetsAllProperties()
    {
        var category = Category.Create("Groceries", CreatedAt);

        Assert.NotEqual(Guid.Empty, category.Id);
        Assert.Equal("Groceries", category.Name);
        Assert.Equal(CreatedAt, category.CreatedAt);
        Assert.Equal(TimeSpan.Zero, category.CreatedAt.Offset);
    }

    [Fact]
    public void Create_TrimsName()
    {
        var category = Category.Create("  Rent  ", CreatedAt);

        Assert.Equal("Rent", category.Name);
    }

    [Fact]
    public void Create_KeepsLetterCasing()
    {
        var category = Category.Create("eLectricity", CreatedAt);

        Assert.Equal("eLectricity", category.Name);
    }

    [Fact]
    public void Create_AcceptsNameAtMaximumLength()
    {
        var name = new string('a', Category.NameMaxLength);

        var category = Category.Create(name, CreatedAt);

        Assert.Equal(name, category.Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Create_WithMissingName_Throws(string? name)
    {
        var exception = Assert.Throws<DomainValidationException>(() => Category.Create(name!, CreatedAt));

        Assert.Equal(["Name is required."], exception.Errors.Values);
        Assert.Equal("name", exception.ParamName);
    }

    [Fact]
    public void Create_WithTooLongName_Throws()
    {
        var name = new string('a', Category.NameMaxLength + 1);

        var exception = Assert.Throws<DomainValidationException>(() => Category.Create(name, CreatedAt));

        Assert.Contains("name", exception.Errors.Keys);
    }

    [Fact]
    public void Create_MeasuresLengthAfterTrimming()
    {
        var name = $"  {new string('a', Category.NameMaxLength)}  ";

        var category = Category.Create(name, CreatedAt);

        Assert.Equal(Category.NameMaxLength, category.Name.Length);
    }

    [Fact]
    public void Rename_WithValidName_ChangesNameOnly()
    {
        var category = Category.Create("Food", CreatedAt);
        var id = category.Id;

        category.Rename("  Groceries ");

        Assert.Equal("Groceries", category.Name);
        Assert.Equal(id, category.Id);
        Assert.Equal(CreatedAt, category.CreatedAt);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Rename_WithInvalidName_ThrowsAndKeepsName(string name)
    {
        var category = Category.Create("Food", CreatedAt);

        Assert.Throws<DomainValidationException>(() => category.Rename(name));

        Assert.Equal("Food", category.Name);
    }

    [Fact]
    public void Validate_WithValidName_ReturnsNoErrors()
    {
        Assert.Empty(Category.Validate("Food"));
    }
}
