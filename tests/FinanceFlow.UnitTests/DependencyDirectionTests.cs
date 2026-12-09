using System.Reflection;
using System.Xml.Linq;
using FinanceFlow.Application;
using FinanceFlow.Domain;
using FinanceFlow.Infrastructure;

namespace FinanceFlow.UnitTests;

/// <summary>
/// Guards the intended dependency direction: Api -> Infrastructure -> Application -> Domain.
/// </summary>
/// <remarks>
/// The rules are checked against the declared references in each <c>.csproj</c> file, because the
/// compiler only emits a reference into an assembly when one of its types is actually used.
/// An unused but declared reference is therefore invisible to the compiled assembly.
/// The compiled assemblies are checked as well, as a second safety net.
/// </remarks>
public class DependencyDirectionTests
{
    private const string DomainProject = "FinanceFlow.Domain";
    private const string ApplicationProject = "FinanceFlow.Application";
    private const string InfrastructureProject = "FinanceFlow.Infrastructure";
    private const string ApiProject = "FinanceFlow.Api";

    // Declared references (.csproj files)

    [Fact]
    public void Domain_DeclaresNoProjectPackageOrFrameworkReferences()
    {
        var references = DeclaredReferences(DomainProject);

        Assert.Empty(references);
    }

    [Fact]
    public void Application_DeclaresOnlyDomainProjectReference()
    {
        var projectReferences = DeclaredProjectReferences(ApplicationProject);

        Assert.Equal([DomainProject], projectReferences);
    }

    [Fact]
    public void Infrastructure_DeclaresOnlyInnerProjectReferences()
    {
        var projectReferences = DeclaredProjectReferences(InfrastructureProject);

        Assert.All(projectReferences, name => Assert.Contains(name, new[] { ApplicationProject, DomainProject }));
        Assert.DoesNotContain(ApiProject, projectReferences);
    }

    // Compiled assemblies

    [Fact]
    public void DomainAssembly_DoesNotReferenceOtherFinanceFlowProjects()
    {
        Assert.Empty(FinanceFlowAssemblyReferences(typeof(DomainAssembly).Assembly));
    }

    [Fact]
    public void DomainAssembly_DoesNotReferenceWebOrInfrastructureFrameworks()
    {
        var frameworkReferences = AssemblyReferenceNames(typeof(DomainAssembly).Assembly)
            .Where(name => name.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal)
                || name.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)
                || name.StartsWith("Microsoft.Extensions", StringComparison.Ordinal));

        Assert.Empty(frameworkReferences);
    }

    [Fact]
    public void ApplicationAssembly_DoesNotReferenceInfrastructureOrApi()
    {
        Assert.All(
            FinanceFlowAssemblyReferences(typeof(ApplicationAssembly).Assembly),
            name => Assert.Equal(DomainProject, name));
    }

    [Fact]
    public void InfrastructureAssembly_DoesNotReferenceApi()
    {
        Assert.DoesNotContain(ApiProject, FinanceFlowAssemblyReferences(typeof(InfrastructureAssembly).Assembly));
    }

    // Helpers

    /// <summary>
    /// Returns every ProjectReference, PackageReference and FrameworkReference declared in the project file,
    /// formatted as "Kind:Name" so a failure message shows exactly what was added.
    /// </summary>
    private static string[] DeclaredReferences(string projectName) =>
        [.. LoadProject(projectName)
            .Descendants()
            .Where(element => element.Name.LocalName is "ProjectReference" or "PackageReference" or "FrameworkReference")
            .Select(element => $"{element.Name.LocalName}:{ReferenceName(element)}")
            .Order(StringComparer.Ordinal)];

    private static string[] DeclaredProjectReferences(string projectName) =>
        [.. LoadProject(projectName)
            .Descendants()
            .Where(element => element.Name.LocalName == "ProjectReference")
            .Select(ReferenceName)
            .Order(StringComparer.Ordinal)];

    private static string ReferenceName(XElement reference)
    {
        var include = (string?)reference.Attribute("Include") ?? (string?)reference.Attribute("Update") ?? string.Empty;

        return reference.Name.LocalName == "ProjectReference"
            ? Path.GetFileNameWithoutExtension(include.Replace('\\', '/'))
            : include;
    }

    private static XDocument LoadProject(string projectName)
    {
        var path = Path.Combine(RepositoryRoot(), "src", projectName, $"{projectName}.csproj");

        Assert.True(File.Exists(path), $"Project file not found: {path}");
        return XDocument.Load(path);
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "FinanceFlow.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root (FinanceFlow.slnx).");
    }

    private static IEnumerable<string> AssemblyReferenceNames(Assembly assembly) =>
        assembly.GetReferencedAssemblies().Select(reference => reference.Name ?? string.Empty);

    private static string[] FinanceFlowAssemblyReferences(Assembly assembly) =>
        [.. AssemblyReferenceNames(assembly)
            .Where(name => name.StartsWith("FinanceFlow.", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)];
}
