using Microsoft.Extensions.DependencyInjection;

namespace PromoBirzha.Application;

public static class DependencyInjection
{
    /// <summary>Сценарии приложения появятся с фазы 1. Без MediatR и AutoMapper «на всякий случай».</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services) => services;
}
