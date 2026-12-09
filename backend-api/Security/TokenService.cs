using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace BackendApi.Security;

/// <summary>
/// Issues short-lived JWTs. In production the token comes from your identity provider
/// (OAuth2 / OpenID Connect); this class only exists so the sample runs on its own.
/// </summary>
public sealed class TokenService
{
    public const string Issuer = "sample-auth";
    public const string Audience = "sample-api";
    private const int LifetimeSeconds = 3600;

    public SymmetricSecurityKey SigningKey { get; }

    public TokenService(IConfiguration config, ILogger<TokenService> log)
    {
        // Key comes from env/secret store. If absent, a random per-process key is generated
        // (fine for a demo: tokens are issued and validated by this same process).
        var key = config["JWT_SIGNING_KEY"];
        if (string.IsNullOrWhiteSpace(key))
        {
            log.LogWarning("JWT_SIGNING_KEY not set - using a random key for this process.");
            SigningKey = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32));
        }
        else
        {
            SigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key));
        }
    }

    public TokenResponse Issue(User user, IReadOnlyList<string> permissions)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Username),
            new(JwtRegisteredClaimNames.Name, user.DisplayName),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString()),
        };
        claims.AddRange(user.Groups.Select(g => new Claim("groups", g)));

        var token = new JwtSecurityToken(
            issuer: Issuer,
            audience: Audience,
            claims: claims,
            expires: DateTime.UtcNow.AddSeconds(LifetimeSeconds),
            signingCredentials: new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256));

        return new TokenResponse(new JwtSecurityTokenHandler().WriteToken(token), "Bearer", LifetimeSeconds,
            user.Username, user.Groups, permissions);
    }
}
