using System.Xml.Linq;
using PromoBirzha.Domain;

namespace PromoBirzha.UnitTests;

/// <summary>DoD фазы 0: Domain не ссылается ни на один NuGet.</summary>
public sealed class ArchitectureTests
{
    [Fact]
    public void Domain_assembly_references_only_framework_and_shared_kernel()
    {
        var foreign = DomainAssembly.Reference
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Where(name => !IsAllowed(name))
            .ToList();

        Assert.True(foreign.Count == 0, "Domain ссылается на лишние сборки: " + string.Join(", ", foreign));
    }

    [Theory]
    [InlineData("src/PromoBirzha.Domain/PromoBirzha.Domain.csproj")]
    [InlineData("src/PromoBirzha.SharedKernel/PromoBirzha.SharedKernel.csproj")]
    public void Core_projects_have_no_package_references(string relativePath)
    {
        var path = Path.Combine(RepositoryRoot.Find(), relativePath);
        var project = XDocument.Load(path);

        var packages = project.Descendants()
            .Where(e => e.Name.LocalName is "PackageReference" or "FrameworkReference")
            .Select(e => (string?)e.Attribute("Include"))
            .ToList();

        Assert.True(packages.Count == 0, $"{relativePath} ссылается на пакеты: " + string.Join(", ", packages));
    }

    private static bool IsAllowed(string assemblyName) =>
        assemblyName.StartsWith("System", StringComparison.Ordinal)
        || assemblyName is "netstandard" or "mscorlib" or "PromoBirzha.SharedKernel";
}
