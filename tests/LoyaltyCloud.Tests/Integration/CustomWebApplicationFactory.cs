extern alias ApiApp;

using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Application.Provisioning;
using LoyaltyCloud.Common.Constants;
using LoyaltyCloud.Common.Services;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Domain.Enums;
using LoyaltyCloud.Infrastructure.Persistence;
using LoyaltyCloud.Infrastructure.Persistence.Seed;
using LoyaltyCloud.Infrastructure.Configuration;
using LoyaltyCloud.Infrastructure.Services.GoogleWallet;
using LoyaltyCloud.Tests.Integration.Fakes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.FileProviders;

namespace LoyaltyCloud.Tests.Integration;

/// <summary>
/// Factory que reemplaza la persistencia con InMemory y los servicios externos
/// (Wallet, APN, Storage) con fakes. Una DB única por instancia — cada test
/// class que la use vía IClassFixture comparte la misma DB; clases distintas
/// están aisladas.
/// </summary>
public sealed class CustomWebApplicationFactory : WebApplicationFactory<ApiApp::Program>
{
    private readonly string _dbName = "KBeautyTests-" + Guid.NewGuid().ToString("N");
    private readonly string? _consentPolicyEnvironment;
    private readonly bool _enableStagingConsentBypass;
    private readonly IDateTimeProvider? _clock;

    /// <summary>Fakes accesibles para que los tests verifiquen las llamadas.</summary>
    public FakeApnService Apn { get; } = new();
    public FakeStorageService Storage { get; } = new();
    public FakeGoogleWalletClient GoogleWallet { get; } = new();

    public CustomWebApplicationFactory() : this(null, false) { }

    internal CustomWebApplicationFactory(string? consentPolicyEnvironment,
        bool enableStagingConsentBypass, IDateTimeProvider? clock = null)
    {
        _consentPolicyEnvironment = consentPolicyEnvironment;
        _enableStagingConsentBypass = enableStagingConsentBypass;
        _clock = clock;
        Environment.SetEnvironmentVariable("Wallet__UseRealPassSigning", "false");
        Environment.SetEnvironmentVariable("Wallet__UseRealApns", "false");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Provee valores mínimos para que AddInfrastructure no falle en arranque.
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = "Server=(test);Database=Test;",
                ["Azure:KeyVaultUri"] = "",
                ["Azure:BlobStorage:ConnectionString"] = "",
                ["Apple:PassTypeIdentifier"] = "pass.com.kbeautymx.loyalty",
                ["Apple:TeamIdentifier"] = "TESTTEAM01",
                ["Apple:WebServiceURL"] = "https://test.local",
                ["AdminApi:SharedSecret"] = "test-admin-api-shared-secret-with-enough-length",
                ["CashierAuth:Issuer"] = "LoyaltyCloud.Tests",
                ["CashierAuth:Audience"] = "LoyaltyCloud.Tests.Cashier",
                ["CashierAuth:AccessTokenMinutes"] = "60",
                ["CashierAuth:SigningKey"] = "test-cashier-auth-signing-key-with-enough-length",
                ["Wallet:UseRealPassSigning"] = "false",
                ["Wallet:UseRealApns"] = "false",
                ["GoogleWallet:Enabled"] = "true",
                ["GoogleWallet:IssuerId"] = "issuer-test",
                ["GoogleWallet:ClassSuffix"] = "loyalty",
                ["GoogleWallet:ObjectIdPrefix"] = "member",
                ["GoogleWallet:ProgramName"] = "KBeauty Loyalty",
                ["GoogleWallet:IssuerName"] = "KBeauty MX",
                ["GoogleWallet:LogoUri"] = "https://api.loyaltycloud.test/assets/google-wallet-logo.png",
                ["GoogleWallet:ServiceAccountJson"] = "{}",
                ["GoogleWallet:SaveUrlBase"] = "https://pay.google.com/gp/v/save",
                [StagingMarketingConsentPolicy.Setting] = _enableStagingConsentBypass.ToString()
            });
        });

        builder.ConfigureTestServices(services =>
        {
            if (_clock is not null)
            {
                services.RemoveAll<IDateTimeProvider>();
                services.AddSingleton<IDateTimeProvider>(_clock);
            }
            if (_consentPolicyEnvironment is not null)
            {
                services.RemoveAll<IHostEnvironment>();
                services.AddSingleton<IHostEnvironment>(new ConsentPolicyTestEnvironment(_consentPolicyEnvironment));
            }
            // Reemplazar DbContext por InMemory.
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsConfiguration<AppDbContext>>();
            services.AddDbContext<AppDbContext>(opts => opts
                .UseInMemoryDatabase(_dbName)
                .ConfigureWarnings(warnings => warnings.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

            // Reemplazar servicios externos por fakes en memoria.
            services.RemoveAll<IPassGeneratorService>();
            services.RemoveAll<IApnService>();
            services.RemoveAll<IStorageService>();
            services.RemoveAll<IGoogleWalletClient>();
            services.RemoveAll<IGoogleWalletCredentialsProvider>();

            services.AddSingleton<IPassGeneratorService, FakePassGeneratorService>();
            services.AddSingleton<IApnService>(Apn);
            services.AddSingleton<IStorageService>(Storage);
            services.AddSingleton<IGoogleWalletClient>(GoogleWallet);
            services.AddSingleton<IGoogleWalletCredentialsProvider, FakeGoogleWalletCredentialsProvider>();
        });
    }

    private sealed class ConsentPolicyTestEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "LoyaltyCloud.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    /// <summary>Crea el schema (aplica HasData seed) — llamar una vez por test class.</summary>
    public async Task EnsureDatabaseCreatedAsync()
    {
        using var scope = Services.CreateScope();
        scope.ServiceProvider
            .GetRequiredService<IMutableTenantContext>()
            .SetTenant(TenantSeed.KBeautyTenantId, TenantSeed.KBeautySlug);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await IntegrationTestSeed.EnsureKBeautyPlatformRowsAsync(db);
        await IntegrationTestSeed.EnsureDefaultTenantLevelsAsync(db);
    }
}
