namespace PromoBirzha.Domain.Profiles;

/// <summary>
/// На каком языке блогер ведёт контент (ADR 0029). В Узбекистане это решает, подходит ли блогер заказчику:
/// узбекоязычная и русскоязычная аудитории — разные. Хранится строкой с именем члена; новые — только в конец.
/// </summary>
public enum ContentLanguage
{
    Uzbek = 1,
    Russian = 2,
    English = 3,
}
