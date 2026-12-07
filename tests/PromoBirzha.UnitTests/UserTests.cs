using PromoBirzha.Domain.Users;

namespace PromoBirzha.UnitTests;

public sealed class UserTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.Zero);

    private static User NewUser() => User.Register("user@example.com", "hash", UserRole.Blogger, Now);

    [Theory]
    [InlineData(UserRole.Admin)]
    [InlineData(UserRole.Moderator)]
    public void Staff_roles_cannot_be_self_registered(UserRole role)
    {
        Assert.Throws<ArgumentException>(() => User.Register("user@example.com", "hash", role, Now));
    }

    [Fact]
    public void Fifth_failed_attempt_locks_the_account()
    {
        var user = NewUser();

        for (var i = 0; i < 4; i++)
        {
            Assert.False(user.RegisterFailedLogin(Now, maxAttempts: 5, TimeSpan.FromMinutes(15)));
        }

        Assert.True(user.RegisterFailedLogin(Now, maxAttempts: 5, TimeSpan.FromMinutes(15)));
        Assert.True(user.IsLockedOut(Now.AddMinutes(14)));
        Assert.False(user.IsLockedOut(Now.AddMinutes(15)));
        Assert.Equal(TimeSpan.FromMinutes(5), user.LockoutRemaining(Now.AddMinutes(10)));
    }

    [Fact]
    public void Successful_login_resets_the_counter()
    {
        var user = NewUser();
        for (var i = 0; i < 4; i++)
        {
            user.RegisterFailedLogin(Now, maxAttempts: 5, TimeSpan.FromMinutes(15));
        }

        user.RegisterSuccessfulLogin();

        Assert.False(user.RegisterFailedLogin(Now, maxAttempts: 5, TimeSpan.FromMinutes(15)));
        Assert.Equal(1, user.FailedLoginCount);
    }

    [Fact]
    public void Password_change_rotates_security_stamp_and_lifts_lockout()
    {
        var user = NewUser();
        var stamp = user.SecurityStamp;
        for (var i = 0; i < 5; i++)
        {
            user.RegisterFailedLogin(Now, maxAttempts: 5, TimeSpan.FromMinutes(15));
        }

        user.ChangePassword("new-hash");

        Assert.NotEqual(stamp, user.SecurityStamp);
        Assert.False(user.IsLockedOut(Now));
    }

    [Fact]
    public void Recovery_code_works_once()
    {
        var user = NewUser();
        user.BeginTwoFactorSetup("protected-secret");
        user.EnableTwoFactor(acceptedStep: 100, ["hash-a", "hash-b"]);

        Assert.True(user.TryUseRecoveryCode("hash-a"));
        Assert.False(user.TryUseRecoveryCode("hash-a"));
        Assert.Equal(new[] { "hash-b" }, user.RecoveryCodeHashes);
    }

    [Fact]
    public void Totp_step_cannot_go_backwards()
    {
        var user = NewUser();
        user.BeginTwoFactorSetup("protected-secret");
        user.EnableTwoFactor(acceptedStep: 100, []);

        Assert.Throws<InvalidOperationException>(() => user.AcceptTotpStep(100));
        user.AcceptTotpStep(101);
        Assert.Equal(101, user.LastTotpStep);
    }

    [Fact]
    public void Session_is_inactive_after_revoke_or_expiry()
    {
        var session = Session.Start(Guid.NewGuid(), AuthMethods.Password, Now, TimeSpan.FromDays(1), "Browser", "127.0.0.1");

        Assert.True(session.IsActive(Now));
        Assert.False(session.IsActive(Now.AddDays(1)));

        session.Revoke(Now, SessionRevokeReasons.Logout);
        Assert.False(session.IsActive(Now));
    }

    [Fact]
    public void Long_user_agent_is_truncated()
    {
        var session = Session.Start(Guid.NewGuid(), AuthMethods.Password, Now, TimeSpan.FromDays(1), new string('a', 1000), null);

        Assert.Equal(Session.UserAgentMaxLength, session.UserAgent!.Length);
    }

    [Fact]
    public void Deleted_user_loses_email_password_and_second_factor()
    {
        var user = NewUser();
        user.BeginTwoFactorSetup("secret");
        user.EnableTwoFactor(1, ["code-hash"]);

        user.Delete(User.DeletedEmail(user.Id), "unusable-hash", Now);

        Assert.True(user.IsDeleted);
        Assert.EndsWith("@deleted.invalid", user.Email, StringComparison.Ordinal);
        Assert.Equal("unusable-hash", user.PasswordHash);
        Assert.False(user.TwoFactorEnabled);
        Assert.Null(user.TwoFactorSecret);
        Assert.Empty(user.RecoveryCodeHashes);
    }
}
