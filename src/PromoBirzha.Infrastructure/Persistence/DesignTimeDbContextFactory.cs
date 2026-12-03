using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace PromoBirzha.Infrastructure.Persistence;

/// <summary>
/// Только для dotnet ef (создание миграций): к базе не подключается,
/// поэтому строка подключения здесь — заглушка без пароля.
/// </summary>
public sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=promobirzha_design_time")
            .Options;

        return new AppDbContext(options);
    }
}
