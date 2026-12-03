using PromoBirzha.Domain.Abstractions;

namespace PromoBirzha.UnitTests;

public sealed class EntityTests
{
    private sealed class TestEntity : Entity
    {
        public TestEntity()
        {
        }

        public TestEntity(Guid id)
            : base(id)
        {
        }
    }

    [Fact]
    public void New_entity_gets_uuid_v7()
    {
        var entity = new TestEntity();

        Assert.Equal(7, entity.Id.Version);
    }

    [Fact]
    public void Ids_are_unique()
    {
        var ids = Enumerable.Range(0, 1_000).Select(_ => new TestEntity().Id).ToHashSet();

        Assert.Equal(1_000, ids.Count);
    }

    [Fact]
    public void Empty_id_is_rejected()
    {
        Assert.Throws<ArgumentException>(() => new TestEntity(Guid.Empty));
    }
}
