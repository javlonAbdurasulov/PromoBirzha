using PromoBirzha.SharedKernel;

namespace PromoBirzha.Application.Catalog;

/// <summary>Каталог блогеров для заказчика: фильтры, сортировка, страницы. Доступен без входа.</summary>
public interface ICatalogService
{
    Task<Result<CatalogPageResponse>> SearchAsync(CatalogQuery query, CancellationToken cancellationToken);

    Task<Result<CatalogFacetsResponse>> GetFacetsAsync(string? platform, CancellationToken cancellationToken);
}
