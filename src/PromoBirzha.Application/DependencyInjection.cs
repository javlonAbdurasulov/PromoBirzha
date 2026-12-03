using Microsoft.Extensions.DependencyInjection;

namespace PromoBirzha.Application;

public static class DependencyInjection
{
    /// <summary>
    /// Здесь регистрируются сценарии, которым не нужна инфраструктура. Сценарии входа реализованы
    /// в Infrastructure (база, хэши, токены), а здесь лежат их контракты: IAuthService и DTO.
    /// Без MediatR и AutoMapper «на всякий случай».
    /// </summary>
    public static IServiceCollection AddApplication(this IServiceCollection services) => services;
}
