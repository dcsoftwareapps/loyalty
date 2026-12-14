extern alias AdminApp;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Application.Points.Commands.AddPoints;
using LoyaltyCloud.Common.Security;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Infrastructure.Persistence;
using LoyaltyCloud.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;
using AudienceSummary = AdminApp::LoyaltyCloud.Admin.Components.CampaignAudienceSummary;

namespace LoyaltyCloud.Tests.Integration;

public sealed class AdminQaRegressionTests
{
    [Theory]
    [InlineData(0, "No hay destinatarios elegibles")]
    [InlineData(2, "2 clientes pueden recibir")]
    public async Task Campaign_audience_feedback_shows_eligibility_without_wallet_exclusion_counts(int eligible, string expected)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        await using var renderer = new HtmlRenderer(services, services.GetRequiredService<ILoggerFactory>());
        var html = await renderer.Dispatcher.InvokeAsync(async () =>
        {
            var parameters = ParameterView.FromDictionary(new Dictionary<string, object?>
            {
                [nameof(AudienceSummary.TotalRecipients)] = eligible
            });
            return WebUtility.HtmlDecode((await renderer.RenderComponentAsync<AudienceSummary>(parameters)).ToHtmlString());
        });
        Assert.Contains(expected, html);
        Assert.DoesNotContain("Sin Wallet", html);
    }

    [Theory]
    [InlineData(false, 10)]
    [InlineData(true, 20)]
    public async Task Points_preview_matches_purchase_without_writing_movements(bool activeCampaign, int expected)
    {
        using var factory = new CustomWebApplicationFactory();
        await factory.EnsureDatabaseCreatedAsync();
        using var client = factory.CreateClient();
        using var registration = await client.PostAsJsonAsync($"/api/public/{TenantSeed.KBeautySlug}/join",
            new { firstName = "QA", lastName = "Preview" });
        registration.EnsureSuccessStatusCode();
        var member = await registration.Content.ReadFromJsonAsync<Member>();
        Assert.NotNull(member);

        using var scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<IMutableTenantContext>()
            .SetTenant(TenantSeed.KBeautyTenantId, TenantSeed.KBeautySlug);
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (activeCampaign)
        {
            var now = DateTime.UtcNow;
            db.Add(new PointCampaign(Guid.NewGuid(), TenantSeed.KBeautyTenantId, "Puntos dobles", "Campaña QA", 2,
                null, PointCampaign.CampaignLevelEligibilityAll, now.AddDays(-1), now.AddDays(1), now));
            await db.SaveChangesAsync();
        }
        var movements = await db.PointTransactions.CountAsync();
        var notifications = await db.LoyaltyNotifications.CountAsync();
        var calls = factory.Apn.Calls.Count;
        var data = new { member.SerialNumber, PurchaseAmount = 100m };
        using var unsigned = await client.PostAsJsonAsync("/api/points/preview", data);
        Assert.Equal(HttpStatusCode.Unauthorized, unsigned.StatusCode);
        using var previewRequest = SignedPost("/api/points/preview", data);
        using var previewResponse = await client.SendAsync(previewRequest);
        previewResponse.EnsureSuccessStatusCode();
        var preview = await previewResponse.Content.ReadFromJsonAsync<PurchasePointsPreview>();
        Assert.NotNull(preview);
        Assert.Equal(expected, preview.Points);
        Assert.Equal(activeCampaign ? "Puntos dobles" : null, preview.CampaignName);
        Assert.Equal(movements, await db.PointTransactions.CountAsync());
        Assert.Equal(notifications, await db.LoyaltyNotifications.CountAsync());
        Assert.Equal(calls, factory.Apn.Calls.Count);

        using var purchaseRequest = SignedPost("/api/points", data);
        using var purchaseResponse = await client.SendAsync(purchaseRequest);
        purchaseResponse.EnsureSuccessStatusCode();
        var purchase = await purchaseResponse.Content.ReadFromJsonAsync<AddPointsResponse>();
        Assert.NotNull(purchase);
        Assert.Equal(preview.Points, purchase.PointsAdded);
    }

    private static HttpRequestMessage SignedPost(string path, object data)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(data, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var timestamp = DateTimeOffset.UtcNow.ToString("O");
        const string operatorId = "qa-preview";
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new("application/json");
        request.Headers.Add(AdminApiSignature.TenantSlugHeader, TenantSeed.KBeautySlug);
        request.Headers.Add(AdminApiSignature.OperatorHeader, operatorId);
        request.Headers.Add(AdminApiSignature.TimestampHeader, timestamp);
        request.Headers.Add(AdminApiSignature.SignatureHeader, AdminApiSignature.CreateSignature(
            "test-admin-api-shared-secret-with-enough-length", "POST", path, timestamp,
            TenantSeed.KBeautySlug, operatorId, body));
        return request;
    }

    private sealed record Member(string SerialNumber);
}
