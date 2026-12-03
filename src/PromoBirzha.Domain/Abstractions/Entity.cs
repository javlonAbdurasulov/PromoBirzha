namespace PromoBirzha.Domain.Abstractions;

/// <summary>
/// Базовая сущность. Идентификатор — UUIDv7: упорядочен по времени (хорош для индексов)
/// и не перебирается, в отличие от автоинкремента. См. docs/adr/0002-uuidv7-ids.md.
/// </summary>
public abstract class Entity
{
    protected Entity()
    {
        Id = Guid.CreateVersion7();
    }

    protected Entity(Guid id)
    {
        if (id == Guid.Empty)
        {
            throw new ArgumentException("Идентификатор сущности не может быть пустым.", nameof(id));
        }

        Id = id;
    }

    // private init: EF Core записывает ключ при чтении из базы, остальной код его не меняет.
    public Guid Id { get; private init; }
}
