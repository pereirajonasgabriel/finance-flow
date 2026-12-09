using System.Reflection;
using FinanceFlow.Application;
using FinanceFlow.Domain;
using FinanceFlow.Infrastructure;

namespace FinanceFlow.UnitTests;

/// <summary>
/// Guards the intended dependency direction: Infrastructure -> Application -> Domain.
/// </summary>
public class DependencyDirectionTests
{
    private static readonly Assembly Domain = typeof(DomainAssembly).Assembly;
    private static readonly Assembly Application = typeof(ApplicationAssembly).Assembly;
    private static readonly Assembly Infrastructure = typeof(InfrastructureAssembly).Assembly;

    [Fact]
    public void Domain_DoesNotReferenceOtherFinanceFlowProjects()
    {
        Assert.Empty(FinanceFlowReferences(Domain));
    }

    [Fact]
    public void Domain_DoesNotReferenceWebOrInfrastructureFrameworks()
    {
        var frameworkReferences = ReferencedAssemblyNames(Domain)
            .Where(name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
                || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
                || name.StartsWith("Microsoft.Extensions", StringComparison.Ordinal));

        Assert.Empty(frameworkReferences);
    }

    [Fact]
    public void Application_DoesNotReferenceInfrastructureOrApi()
    {
        // The compiler only emits references to assemblies whose types are actually used,
        // so this checks that nothing other than Domain is used, not that Domain is used.
        Assert.All(FinanceFlowReferences(Application), name => Assert.Equal("FinanceFlow.Domain", name));
    }

    [Fact]
    public void Infrastructure_DoesNotReferenceApi()
    {
        Assert.DoesNotContain("FinanceFlow.Api", FinanceFlowReferences(Infrastructure));
    }

    private static IEnumerable<string> ReferencedAssemblyNames(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty);

    private static string[] FinanceFlowReferences(Assembly assembly) =>
        [.. ReferencedAssemblyNames(assembly)
            .Where(name => name.StartsWith("FinanceFlow.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];
}
