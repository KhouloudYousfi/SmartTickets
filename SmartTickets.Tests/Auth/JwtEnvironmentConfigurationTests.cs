using System.IdentityModel.Tokens.Jwt;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.IdentityModel.Tokens;
using SmartTickets.Api.Configuration;
using SmartTickets.Core.Entities;
using SmartTickets.Core.Enums;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;
using Xunit;

namespace SmartTickets.Tests.Auth;

[CollectionDefinition("JWT environment configuration", DisableParallelization = true)]
public sealed class JwtEnvironmentConfigurationCollection
{
}

[Collection("JWT environment configuration")]
public sealed class JwtEnvironmentConfigurationTests
{
    [Fact]
    public void Resolve_RequiresEnvironmentSecretOutsideDevelopment()
    {
        const string developmentSecret = "local-user-secrets-integration-key-with-32-bytes";

        var exception = Assert.Throws<InvalidOperationException>(() =>
            JwtSecretConfiguration.Resolve(null, developmentSecret, isDevelopment: false));

        Assert.DoesNotContain(developmentSecret, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_UsesDevelopmentUserSecretWhenEnvironmentSecretIsAbsent()
    {
        const string developmentSecret = "local-user-secrets-integration-key-with-32-bytes";

        var secret = JwtSecretConfiguration.Resolve(null, developmentSecret, isDevelopment: true);

        Assert.Equal(developmentSecret, secret);
    }

    [Fact]
    public void Resolve_EnforcesMinimumUtf8ByteLength()
    {
        const string thirtyOneByteSecret = "éèêëēėęěíìîïīįı";
        const string thirtyTwoByteSecret = "éèêëēėęěíìîïīįıñ";

        Assert.Throws<InvalidOperationException>(() =>
            JwtSecretConfiguration.Resolve(thirtyOneByteSecret, null, isDevelopment: false));
        Assert.Equal(
            thirtyTwoByteSecret,
            JwtSecretConfiguration.Resolve(thirtyTwoByteSecret, null, isDevelopment: false));
    }

    [Fact]
    public void Resolve_RejectsInvalidEnvironmentSecretWithoutFallingBackToDevelopmentSecret()
    {
        const string developmentSecret = "local-user-secrets-integration-key-with-32-bytes";

        var exception = Assert.Throws<InvalidOperationException>(() =>
            JwtSecretConfiguration.Resolve("short", developmentSecret, isDevelopment: true));

        Assert.DoesNotContain(developmentSecret, exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ChangeMe-ChangeMe-ChangeMe-ChangeMe")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    [InlineData("abcdefghijklmnopqrstuvwxyz123456")]
    public void Resolve_RejectsPlaceholderAndManifestlyWeakSecrets(string secret)
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            JwtSecretConfiguration.Resolve(secret, null, isDevelopment: false));

        Assert.DoesNotContain(secret, exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void GenerateAccessToken_EnvironmentValuesOverrideConfiguration()
    {
        const string environmentSecret = "r3-test-only-environment-signing-key-with-32-bytes";
        const string environmentIssuer = "R3EnvironmentIssuer";
        const string environmentAudience = "R3EnvironmentAudience";
        var previousSecret = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_SECRET");
        var previousIssuer = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_ISSUER");
        var previousAudience = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_AUDIENCE");

        try
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", environmentSecret);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_ISSUER", environmentIssuer);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_AUDIENCE", environmentAudience);

            using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:SecretKey"] = "configuration-only-signing-key-with-at-least-32-bytes",
                    ["Jwt:Issuer"] = "ConfigurationIssuer",
                    ["Jwt:Audience"] = "ConfigurationAudience",
                    ["Jwt:AccessTokenExpirationMinutes"] = "15"
                })
                .Build();
            var service = new TokenService(context, configuration, new HttpContextAccessor());
            var token = service.GenerateAccessToken(new AppUser
            {
                Id = 42,
                Email = "user@example.test",
                Nom = "Test",
                Prenom = "User",
                IsEmailVerified = true,
                AuthProvider = AuthProvider.Local
            });
            var validationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = environmentIssuer,
                ValidateAudience = true,
                ValidAudience = environmentAudience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(environmentSecret)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromMinutes(1)
            };

            var principal = new JwtSecurityTokenHandler().ValidateToken(
                token,
                validationParameters,
                out var validatedToken);

            Assert.Equal(environmentIssuer, ((JwtSecurityToken)validatedToken).Issuer);
            Assert.Contains(principal.Claims, claim => claim.Type == "aud" && claim.Value == environmentAudience);
        }
        finally
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", previousSecret);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_ISSUER", previousIssuer);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_AUDIENCE", previousAudience);
        }
    }

    [Fact]
    public void GenerateAccessToken_InvalidEnvironmentSigningKeyDoesNotFallBackToConfiguration()
    {
        var previousSecret = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_SECRET");

        try
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", "short");

            using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:SecretKey"] = "configuration-only-signing-key-with-at-least-32-bytes",
                    ["Jwt:AccessTokenExpirationMinutes"] = "15"
                })
                .Build();
            var service = new TokenService(context, configuration, new HttpContextAccessor());

            Assert.Throws<InvalidOperationException>(() => service.GenerateAccessToken(new AppUser
            {
                Id = 42,
                Email = "user@example.test",
                Nom = "Test",
                Prenom = "User",
                IsEmailVerified = true,
                AuthProvider = AuthProvider.Local
            }));
        }
        finally
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", previousSecret);
        }
    }

    [Fact]
    public void GenerateAccessToken_ValidatesSignatureExpirationIssuerAndAudience()
    {
        var signingSecret = Convert.ToBase64String(RandomNumberGenerator.GetBytes(48));
        const string issuer = "SmartTicketsTestIssuer";
        const string audience = "SmartTicketsTestAudience";
        var previousSecret = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_SECRET");
        var previousIssuer = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_ISSUER");
        var previousAudience = Environment.GetEnvironmentVariable("SMARTTICKETS_JWT_AUDIENCE");

        try
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", null);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_ISSUER", null);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_AUDIENCE", null);

            using var context = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
            var configuration = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Jwt:SecretKey"] = signingSecret,
                    ["Jwt:Issuer"] = issuer,
                    ["Jwt:Audience"] = audience,
                    ["Jwt:AccessTokenExpirationMinutes"] = "15"
                })
                .Build();
            var service = new TokenService(context, configuration, new HttpContextAccessor());
            var user = new AppUser
            {
                Id = 42,
                Email = "user@example.test",
                Nom = "Test",
                Prenom = "User",
                IsEmailVerified = true,
                AuthProvider = AuthProvider.Local
            };
            var generationStartedAt = DateTime.UtcNow;
            var token = service.GenerateAccessToken(user);
            var generationFinishedAt = DateTime.UtcNow;
            var handler = new JwtSecurityTokenHandler();
            var validationParameters = new TokenValidationParameters
            {
                ValidateIssuer = true,
                ValidIssuer = issuer,
                ValidateAudience = true,
                ValidAudience = audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingSecret)),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.Zero
            };

            var principal = handler.ValidateToken(token, validationParameters, out var validatedToken);
            var validatedJwt = Assert.IsType<JwtSecurityToken>(validatedToken);

            Assert.Equal(SecurityAlgorithms.HmacSha256, validatedJwt.Header.Alg);
            Assert.False(string.IsNullOrWhiteSpace(validatedJwt.RawSignature));
            Assert.Equal(issuer, validatedJwt.Issuer);
            Assert.Equal(audience, Assert.Single(validatedJwt.Audiences));
            Assert.Equal(user.Id.ToString(), validatedJwt.Subject);
            Assert.InRange(
                validatedJwt.ValidTo,
                generationStartedAt.AddMinutes(15).AddSeconds(-2),
                generationFinishedAt.AddMinutes(15).AddSeconds(2));
            Assert.Equal(user.Id.ToString(), principal.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value);
            Assert.Equal(user.Email, principal.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value);
            Assert.Equal(user.Prenom, principal.FindFirst(System.Security.Claims.ClaimTypes.GivenName)?.Value);
            Assert.Equal(user.Nom, principal.FindFirst(System.Security.Claims.ClaimTypes.Surname)?.Value);
            Assert.Equal("local", principal.FindFirst("auth_provider")?.Value);
            Assert.True(Guid.TryParse(validatedJwt.Id, out _));

            var wrongKeyParameters = validationParameters.Clone();
            wrongKeyParameters.IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes("different-test-signing-key-with-at-least-32-bytes"));
            Assert.ThrowsAny<SecurityTokenException>(() =>
                handler.ValidateToken(token, wrongKeyParameters, out _));

            var wrongIssuerParameters = validationParameters.Clone();
            wrongIssuerParameters.ValidIssuer = "DifferentTestIssuer";
            Assert.ThrowsAny<SecurityTokenException>(() =>
                handler.ValidateToken(token, wrongIssuerParameters, out _));

            var wrongAudienceParameters = validationParameters.Clone();
            wrongAudienceParameters.ValidAudience = "DifferentTestAudience";
            Assert.ThrowsAny<SecurityTokenException>(() =>
                handler.ValidateToken(token, wrongAudienceParameters, out _));

            var expiredToken = new JwtSecurityToken(
                issuer,
                audience,
                [new System.Security.Claims.Claim("sub", user.Id.ToString())],
                notBefore: DateTime.UtcNow.AddMinutes(-20),
                expires: DateTime.UtcNow.AddMinutes(-10),
                signingCredentials: new SigningCredentials(
                    new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingSecret)),
                    SecurityAlgorithms.HmacSha256));
            Assert.Throws<SecurityTokenExpiredException>(() =>
                handler.ValidateToken(handler.WriteToken(expiredToken), validationParameters, out _));

            var tokenParts = token.Split('.');
            var modifiedPayload = System.Text.Json.Nodes.JsonNode.Parse(
                    Encoding.UTF8.GetString(Base64UrlEncoder.DecodeBytes(tokenParts[1])))!
                .AsObject();
            modifiedPayload[JwtRegisteredClaimNames.Sub] = "43";
            var modifiedToken = string.Join(
                ".",
                new[]
                {
                    tokenParts[0],
                    Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(modifiedPayload.ToJsonString())),
                    tokenParts[2]
                });
            Assert.ThrowsAny<SecurityTokenException>(() =>
                handler.ValidateToken(modifiedToken, validationParameters, out _));

            Assert.Throws<SecurityTokenMalformedException>(() =>
                handler.ValidateToken("not-a-jwt", validationParameters, out _));
        }
        finally
        {
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_SECRET", previousSecret);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_ISSUER", previousIssuer);
            Environment.SetEnvironmentVariable("SMARTTICKETS_JWT_AUDIENCE", previousAudience);
        }
    }
}
