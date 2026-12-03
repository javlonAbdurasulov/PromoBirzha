namespace PromoBirzha.Domain.Users;

/// <summary>Роль хранится строкой: числа в базе нельзя переставлять, имена — можно читать глазами.</summary>
public enum UserRole
{
    Blogger = 1,
    Company = 2,
    Moderator = 3,
    Admin = 4,
}
