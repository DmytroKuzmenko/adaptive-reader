namespace AdaptiveReader.Core.Users;

/// <summary>The only way module code learns who is acting. Every query on user data filters by <see cref="Id"/>.</summary>
public interface ICurrentUser
{
    Guid Id { get; }
}

/// <summary>
/// Identifies the one user row of the personal deployment. <c>--migrate</c> and the development seed create it;
/// the login endpoint issues a cookie for it.
/// </summary>
public static class SeededUser
{
    public static readonly Guid Id = new("00000000-0000-7000-8000-000000000001");
}
