using System.Security.Cryptography;
using Kestrel.Bank;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace GoLive.Studio.Hosting;

/// <summary>Someone who can sign in to the banking app.</summary>
public sealed record Persona(string UserId, string Name, int ClientId, Guid CrmContactId)
{
    public static readonly Persona Naledi = new("naledi", "Naledi Dlamini", SeedData.NalediId, SeedData.NalediCrm);
    /// <summary>Works for Naledi's company. Same client, different person, so able to approve her payments.</summary>
    public static readonly Persona Sizwe = new("sizwe", "Sizwe Mthembu", SeedData.NalediId, SeedData.NalediCrm);
    public static readonly Persona Tariq = new("tariq", "Tariq Naidoo", SeedData.TariqId, SeedData.TariqCrm);

    public static Persona Crowd(int index)
    {
        var id = SeedData.FirstCrowdClient + index % SeedData.CrowdSize;
        return new Persona($"client{id}", SeedData.CrowdName(index % SeedData.CrowdSize), id, SeedData.CrowdCrm(id));
    }

    public static Persona? Find(string userId) => new[] { Naledi, Sizwe, Tariq }.FirstOrDefault(p => p.UserId == userId);
}

/// <summary>The bank's identity provider. Signs access tokens with a key that lives as long as the process.</summary>
public static class TokenIssuer
{
    public const string Issuer = "https://identity.kestrel.example";
    public const string Audience = "kestrel-bank-api";

    internal static readonly SymmetricSecurityKey Key = new(RandomNumberGenerator.GetBytes(32));

    public static string IssueFor(Persona persona) => new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
    {
        Issuer = Issuer,
        Audience = Audience,
        Expires = DateTime.UtcNow.AddHours(12),
        SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256),
        Claims = new Dictionary<string, object>
        {
            ["sub"] = persona.UserId,
            ["name"] = persona.Name,
            [CurrentClient.ClientIdClaim] = persona.ClientId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            [CurrentClient.CrmIdClaim] = persona.CrmContactId.ToString(),
        },
    });
}
