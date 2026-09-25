using AutoCast.Infrastructure.Identity;

namespace AutoCast.Tests.Support;

internal sealed class TestIdentityUserBuilder
{
    private string _email = $"autocast-{Guid.NewGuid():N}@example.test";

    public TestIdentityUserBuilder WithEmail(string email)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(email);
        _email = email;
        return this;
    }

    public ApplicationUser Build() =>
        new()
        {
            Email = _email,
            UserName = _email
        };
}
