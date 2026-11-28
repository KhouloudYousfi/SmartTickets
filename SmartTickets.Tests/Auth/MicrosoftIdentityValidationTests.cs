using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using SmartTickets.Core.DTOs.Auth;
using SmartTickets.Core.Interfaces;
using SmartTickets.Infrastructure.Data;
using SmartTickets.Infrastructure.Services;

namespace SmartTickets.Tests.Auth;

public sealed class MicrosoftIdentityValidationTests
{
    [Fact]
    public void MicrosoftIssuerMustMatchSignedTenantClaim()
    {
        var tokenTenant = Guid.NewGuid();
        var otherTenant = Guid.NewGuid();
        var token = new JwtSecurityToken(
            issuer: $"https://login.microsoftonline.com/{tokenTenant:D}/v2.0",
            claims: [new Claim("tid", tokenTenant.ToString("D"))]);

        Assert.Throws<SecurityTokenInvalidIssuerException>(() =>
            AuthService.ValidateMicrosoftIssuer(
                $"https://login.microsoftonline.com/{otherTenant:D}/v2.0",
                token,
                "common"));
    }

    [Fact]
    public void ConfiguredSingleTenantRejectsTokensFromAnotherTenant()
    {
        var tokenTenant = Guid.NewGuid();
        var configuredTenant = Guid.NewGuid();
        var issuer = $"https://login.microsoftonline.com/{tokenTenant:D}/v2.0";
        var token = new JwtSecurityToken(
            issuer: issuer,
            claims: [new Claim("tid", tokenTenant.ToString("D"))]);

        Assert.Throws<SecurityTokenInvalidIssuerException>(() =>
            AuthService.ValidateMicrosoftIssuer(issuer, token, configuredTenant.ToString("D")));
    }

    [Fact]
    public void MicrosoftTokenValidationRejectsWrongAudience()
    {
        var tenantId = Guid.NewGuid();
        var signingKey = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes("test-only-microsoft-token-signing-key"));
        var token = CreateSignedToken(
            tenantId,
            "different-client",
            new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));
        var parameters = AuthService.CreateMicrosoftTokenValidationParameters(
            "expected-client",
            "common",
            new SecurityKey[] { signingKey },
            CreateReplayCache());

        Assert.Throws<SecurityTokenInvalidAudienceException>(() =>
            new JwtSecurityTokenHandler().ValidateToken(token, parameters, out _));
    }

    [Fact]
    public void MicrosoftIdTokenIsRejectedWhenReplayed()
    {
        var tenantId = Guid.NewGuid();
        var signingKey = new SymmetricSecurityKey(
            Encoding.UTF8.GetBytes("test-only-microsoft-token-signing-key"));
        var token = CreateSignedToken(
            tenantId,
            "expected-client",
            new SigningCredentials(signingKey, SecurityAlgorithms.HmacSha256));
        var parameters = AuthService.CreateMicrosoftTokenValidationParameters(
            "expected-client",
            "common",
            new SecurityKey[] { signingKey },
            CreateReplayCache());
        var handler = new JwtSecurityTokenHandler();

        handler.ValidateToken(token, parameters, out _);

        Assert.Throws<SecurityTokenReplayDetectedException>(() =>
            handler.ValidateToken(token, parameters, out _));
    }

    [Fact]
    public async Task InMemoryReplayCacheAllowsOnlyOneConcurrentInsert()
    {
        var cache = CreateReplayCache();
        const string token = "test-only-id-token";
        var expiresAt = DateTime.UtcNow.AddMinutes(5);

        var results = await Task.WhenAll(
            Enumerable.Range(0, 32)
                .Select(_ => Task.Run(() => cache.TryAdd(token, expiresAt))));

        Assert.Single(results, result => result);
        Assert.Equal(31, results.Count(result => !result));
    }

    [Fact]
    public async Task MicrosoftLoginIsDisabledByDefaultWithoutNeedingReplayCache()
    {
        await using var context = new SmartTickets.Infrastructure.Data.AppDbContext(
            new DbContextOptionsBuilder<SmartTickets.Infrastructure.Data.AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var service = new AuthService(
            context,
            Mock.Of<ITokenService>(),
            new ConfigurationBuilder().Build());

        await Assert.ThrowsAsync<NotSupportedException>(() =>
            service.MicrosoftLoginAsync(
                new MicrosoftLoginRequest { IdToken = "untrusted-token" },
                new DefaultHttpContext().Response));
    }

    [Fact]
    public void AuthServiceCanBeResolvedWithoutReplayCacheWhenMicrosoftLoginIsDisabled()
    {
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(options =>
            options.UseInMemoryDatabase(Guid.NewGuid().ToString()));
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        services.AddSingleton(Mock.Of<ITokenService>());
        services.AddScoped<IAuthService, AuthService>();

        using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();

        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IAuthService>());
    }

    [Fact]
    public async Task EnabledMicrosoftLoginRejectsMissingTenantAndClientBeforeTokenValidation()
    {
        await using var context = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>()
                .UseInMemoryDatabase(Guid.NewGuid().ToString())
                .Options);
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AzureAd:Enabled"] = "true"
            })
            .Build();
        var service = new AuthService(context, Mock.Of<ITokenService>(), configuration);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.MicrosoftLoginAsync(
                new MicrosoftLoginRequest { IdToken = "untrusted-token" },
                new DefaultHttpContext().Response));
    }

    private static ITokenReplayCache CreateReplayCache() =>
        new InMemoryTokenReplayCache(
            new MemoryCache(new MemoryCacheOptions()),
            TimeSpan.FromMinutes(5));

    private static string CreateSignedToken(
        Guid tenantId,
        string audience,
        SigningCredentials signingCredentials)
    {
        var token = new JwtSecurityToken(
            issuer: $"https://login.microsoftonline.com/{tenantId:D}/v2.0",
            audience: audience,
            claims: new[] { new Claim("tid", tenantId.ToString("D")) },
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: signingCredentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}
