namespace Ecosystem.Sync.Server;

public interface ISpaceGrants
{
    IReadOnlyDictionary<string, SpaceAccess> For(string subject);
}

public interface ISessionRevocations
{
    bool IsRevoked(string subject, string? sessionId, string? tokenId);
}

