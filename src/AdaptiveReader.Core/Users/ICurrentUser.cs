namespace AdaptiveReader.Core.Users;

/// <summary>The only way module code learns who is acting. Every query on user data filters by <see cref="Id"/>.</summary>
public interface ICurrentUser
{
    Guid Id { get; }
}

/// <summary>Identifies the one user row created by the development seed.</summary>
public static class SeededUser
{
    public static readonly Guid Id = new("00000000-0000-7000-8000-000000000001");
}

/// <summary>Returns the seeded user. Replaced by a cookie-backed implementation in the authentication slice.</summary>
public sealed class SeededCurrentUser : ICurrentUser
{
    public Guid Id => SeededUser.Id;
}
