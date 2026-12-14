using System.Data;
using LoyaltyCloud.Application;
using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Application.Provisioning;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Domain.Enums;
using LoyaltyCloud.Infrastructure;
using LoyaltyCloud.Infrastructure.Persistence;
using LoyaltyCloud.Infrastructure.Services;
using MediatR;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LoyaltyCloud.Tools;

internal static class StagingDemoCommand
{
    private const string SqlServerName = "sql-loyaltycloud-stg-01";
    private const string SqlHost = SqlServerName + ".database.windows.net";
    private const string SqlEndpoint = "tcp:" + SqlHost + ",1433";
    private const string DatabaseName = "LoyaltyCloudStg";
    private const string ConnectionVariable = "LOYALTYCLOUD_STG_SQL_CONNECTION_STRING";
    private const string AdminUsername = "admin";
    private const string CashierUsername = "cajero";

    private static readonly DemoTenant[] DemoTenants =
    [
        new("demo-puntos", "Demo Puntos", LoyaltyProgramType.Points, "DEMO_PUNTOS"),
        new("demo-sellos", "Demo Sellos", LoyaltyProgramType.Stamps, "DEMO_SELLOS")
    ];

    public static async Task<int> RunAsync(string[] args)
    {
        var updatePasswords = args is ["--confirm-stg", "--update-qa-passwords"];
        var dotnetEnvironment = Environment.GetEnvironmentVariable("DOTNET_ENVIRONMENT");
        var aspnetEnvironment = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT");
        if ((!updatePasswords && args is not ["--confirm-stg"])
            || (dotnetEnvironment ?? aspnetEnvironment) != Environments.Staging
            || (aspnetEnvironment is not null && aspnetEnvironment != Environments.Staging))
        {
            Console.Error.WriteLine("Se requiere --confirm-stg y ambiente Staging sin valores de ambiente contradictorios.");
            return 2;
        }

        var connectionString = ReadStagingConnection();
        if (connectionString is null)
        {
            Console.Error.WriteLine($"Se requiere una conexión SQL autenticada al destino STG exacto en {ConnectionVariable}.");
            return 2;
        }

        if (!HasResolvedSetting("SuperAdmin__Username") || !HasResolvedSetting("SuperAdmin__PasswordHash"))
        {
            Console.Error.WriteLine("Faltan los valores resueltos de la configuración existente de SuperAdmin para STG.");
            return 2;
        }

        try
        {
            var configuration = new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["ConnectionStrings:DefaultConnection"] = connectionString,
                    ["Azure:KeyVaultUri"] = "https://kv-loyaltycloud-stg-01.vault.azure.net/"
                }).Build();
            var environment = new ToolHostEnvironment(Environments.Staging, Directory.GetCurrentDirectory());
            var services = new ServiceCollection();
            services.AddLogging(); // No providers: keep SQL and provisioning exception details out of command output.
            services.AddSingleton<IConfiguration>(configuration);
            services.AddSingleton<IHostEnvironment>(environment);
            services.AddApplication();
            services.AddInfrastructure(configuration, environment);
            services.AddScoped<TenantStaffService>();

            await using var provider = services.BuildServiceProvider(validateScopes: true);
            await using var scope = provider.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tenantContext = scope.ServiceProvider.GetRequiredService<IMutableTenantContext>();
            var sender = scope.ServiceProvider.GetRequiredService<ISender>();
            var staff = scope.ServiceProvider.GetRequiredService<TenantStaffService>();

            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();
                tenantContext.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                await VerifyConnectedTargetAsync(db);

                foreach (var demo in DemoTenants)
                {
                    await EnsureDemoAsync(db, tenantContext, sender, staff, demo, updatePasswords);
                    tenantContext.Clear();
                }

                await transaction.CommitAsync();
            });
        }
        catch (SeedConflictException ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
        catch (Exception)
        {
            Console.Error.WriteLine("Falló la inicialización STG. Verifica conectividad SQL, permisos y esquema aplicado.");
            return 1;
        }

        Console.WriteLine(updatePasswords ? "Contraseñas QA de STG actualizadas." : "Inicialización STG completada para demo-puntos y demo-sellos.");
        return 0;
    }

    private static string? ReadStagingConnection()
    {
        try
        {
            var input = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable(ConnectionVariable) ?? "");
            var source = input.DataSource.ToLowerInvariant();
            if (source != SqlHost && source != "tcp:" + SqlHost && source != SqlHost + ",1433" && source != SqlEndpoint)
                return null;

            if (input.InitialCatalog != DatabaseName
                || input.IntegratedSecurity
                || input.Authentication is not (SqlAuthenticationMethod.NotSpecified or SqlAuthenticationMethod.SqlPassword)
                || string.IsNullOrWhiteSpace(input.UserID)
                || string.IsNullOrWhiteSpace(input.Password))
                return null;

            // Rebuild the connection so supplied routing, certificate and logging options cannot affect it.
            return new SqlConnectionStringBuilder
            {
                DataSource = SqlEndpoint,
                InitialCatalog = DatabaseName,
                UserID = input.UserID,
                Password = input.Password,
                ["Encrypt"] = true,
                TrustServerCertificate = false
            }.ConnectionString;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException)
        {
            return null;
        }
    }

    private static bool HasResolvedSetting(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return !string.IsNullOrWhiteSpace(value)
            && !value.TrimStart().StartsWith("@Microsoft.KeyVault(", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task VerifyConnectedTargetAsync(AppDbContext db)
    {
        var destinations = await db.Database.SqlQueryRaw<string>(
            "SELECT CONCAT(CONVERT(nvarchar(128), SERVERPROPERTY('ServerName')), N'/', DB_NAME()) AS [Value]")
            .ToListAsync();
        var destination = destinations.Single();
        if (!string.Equals(destination, $"{SqlServerName}/{DatabaseName}", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(destination, $"{SqlHost}/{DatabaseName}", StringComparison.OrdinalIgnoreCase))
            throw new SeedConflictException("SQL reportó un servidor o una base distintos del destino STG autorizado.");
    }

    private static async Task EnsureDemoAsync(
        AppDbContext db, IMutableTenantContext tenantContext, ISender sender, TenantStaffService staff, DemoTenant demo,
        bool updatePasswords)
    {
        var matches = await db.Tenants.AsNoTracking()
            .Where(tenant => tenant.Slug == demo.Slug || tenant.DisplayName == demo.DisplayName)
            .ToListAsync();
        if (matches.Count > 1 || (matches.Count == 1
            && (matches[0].Slug != demo.Slug || matches[0].DisplayName != demo.DisplayName || !matches[0].IsActive)))
            throw new SeedConflictException($"{demo.Slug}: conflicto de identidad, slug o estado del negocio.");

        var tenant = matches.SingleOrDefault();
        if (tenant is null)
        {
            if (updatePasswords)
                throw new SeedConflictException($"{demo.Slug}: el tenant requerido no existe.");

            var provisioned = await sender.Send(new ProvisionTenantCommand(
                demo.Slug, demo.DisplayName, TimeZoneId: null, AdminUsername: AdminUsername,
                AdminPassword: ReadPassword(demo, TenantUserRole.Admin), ProgramType: demo.ProgramType));
            if (provisioned.IsFailure)
                throw new SeedConflictException($"{demo.Slug}: el aprovisionamiento normal rechazó el alta del negocio.");

            // ProvisionTenantService creates the first Admin and sets the tenant context.
        }
        else
        {
            if (tenant.ProgramType != demo.ProgramType)
                throw new SeedConflictException($"{demo.Slug}: conflicto de programa de lealtad.");

            tenantContext.SetTenant(tenant.Id, tenant.Slug);
            await EnsureUserAsync(db, staff, demo, AdminUsername, TenantUserRole.Admin, updatePasswords);
        }

        await EnsureUserAsync(db, staff, demo, CashierUsername, TenantUserRole.Cashier, updatePasswords);
    }

    private static async Task EnsureUserAsync(
        AppDbContext db, TenantStaffService staff, DemoTenant demo, string username, TenantUserRole role,
        bool updatePasswords)
    {
        var normalized = TenantAdminUser.NormalizeUsername(username);
        var existing = await db.TenantAdminUsers.AsNoTracking()
            .Where(user => user.NormalizedUsername == normalized)
            .Select(user => new { user.Id, user.NormalizedUsername, user.Role, user.IsActive })
            .SingleOrDefaultAsync();
        if (existing is not null)
        {
            if (existing.NormalizedUsername != normalized || existing.Role != role || !existing.IsActive)
                throw new SeedConflictException($"{demo.Slug}: conflicto de identidad, rol o estado de {role}.");
            if (updatePasswords)
            {
                var updated = await staff.ResetPasswordAsync(existing.Id, ReadPassword(demo, role));
                if (updated.IsFailure)
                    throw new SeedConflictException($"{demo.Slug}: el servicio de personal rechazó la actualización de {role}.");
            }
            return;
        }

        if (updatePasswords)
            throw new SeedConflictException($"{demo.Slug}: falta la cuenta de {role}.");

        var created = await staff.CreateAsync(username, ReadPassword(demo, role), role);
        if (created.IsFailure)
            throw new SeedConflictException($"{demo.Slug}: el servicio de personal rechazó el alta de {role}.");
    }

    private static string ReadPassword(DemoTenant demo, TenantUserRole role)
    {
        var variable = $"LOYALTYCLOUD_STG_{demo.VariablePrefix}_{role.ToString().ToUpperInvariant()}_PASSWORD";
        var password = Environment.GetEnvironmentVariable(variable);
        if (string.IsNullOrWhiteSpace(password) || password.Length < TenantStaffService.MinimumPasswordLength)
            throw new SeedConflictException($"{demo.Slug}: se requiere una contraseña válida en {variable} para crear {role}.");

        return password;
    }

    private sealed record DemoTenant(string Slug, string DisplayName, LoyaltyProgramType ProgramType, string VariablePrefix);
    private sealed class SeedConflictException(string message) : Exception(message)
    {
    }
}
