namespace PromoBirzha.Domain.Profiles;

/// <summary>
/// Тематики блогеров — общий список вместо свободного текста (ADR 0026): по ним выбирают в поиске на главной
/// и в каталоге. Хранятся строкой с именем члена, поэтому имена не переименовываем; новые — только в конец.
/// Подписи на русском — на фронте (<c>features/catalog/topics.ts</c>).
/// </summary>
public enum BloggerTopic
{
    Lifestyle = 1,
    Beauty = 2,
    Fashion = 3,
    Food = 4,
    Travel = 5,
    Family = 6,
    Fitness = 7,
    Health = 8,
    Humor = 9,
    Music = 10,
    Movies = 11,
    Education = 12,
    Business = 13,
    Tech = 14,
    Auto = 15,
    Gaming = 16,
    Pets = 17,
    Home = 18,
    RealEstate = 19,
    CityNews = 20,
}
