namespace Berber.Api.Auth;

public sealed record CsrfResponse(string Token);

public sealed record LoginRequest(string? Email, string? Password);

public sealed record MeResponse(string Email, string Role, Guid? BarberId);

public sealed record CreateInviteRequest(string? Email);

public sealed record InviteCreatedResponse(string InviteUrl, DateTimeOffset ExpiresUtc);

public sealed record InviteInfoResponse(string Email, DateTimeOffset ExpiresUtc);

public sealed record AcceptInviteRequest(string? Token, string? Password, string? DisplayName);
