namespace AdaptiveReader.Core.Users;

/// <summary>The only way module code learns who is acting. Every query on user data filters by <see cref="Id"/>.</summary>
public interface ICurrentUser
{
    Guid Id { get; }
}

/// <summary>
/// The owner: the one user row created by the development seed and by <c>--migrate</c>. The login endpoint signs in
/// as this user (single-password deployment, DECISIONS D6).
/// </summary>
public static class SeededUser
{
    public static readonly Guid Id = new("00000000-0000-7000-8000-000000000001");
}
