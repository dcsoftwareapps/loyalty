using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Application.Notifications.Custom;
using LoyaltyCloud.Common.Results;
using LoyaltyCloud.Common.Services;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Domain.Repositories;
using LoyaltyCloud.Application.Notifications.Custom.Commands.ProcessCustomNotificationCampaign;
using MediatR;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace LoyaltyCloud.Application.Notifications.Custom.Commands.CreateCustomNotificationCampaign;

public sealed class CreateCustomNotificationCampaignHandler
    : IRequestHandler<CreateCustomNotificationCampaignCommand, Result<CustomNotificationCampaignDto>>
{
    private readonly IPromotionalNotificationPolicy _promotions;
    private readonly ICustomNotificationCampaignRepository _campaigns;
    private readonly ITenantContext _tenantContext;
    private readonly IUnitOfWork _uow;
    private readonly IDateTimeProvider _dt;
    private readonly ICustomNotificationAudienceReadService _audience;
    private readonly ICustomCampaignSnapshotWriter _snapshot;
    private readonly ISender _sender;
    private readonly ILogger<CreateCustomNotificationCampaignHandler> _logger;

    public CreateCustomNotificationCampaignHandler(
        IPromotionalNotificationPolicy promotions,
        ICustomNotificationCampaignRepository campaigns,
        ITenantContext tenantContext,
        IUnitOfWork uow,
        IDateTimeProvider dt,
        ISender sender,
        ILogger<CreateCustomNotificationCampaignHandler> logger,
        ICustomNotificationAudienceReadService audience,
        ICustomCampaignSnapshotWriter snapshot)
    {
        _promotions = promotions;
        _campaigns = campaigns;
        _tenantContext = tenantContext;
        _uow = uow;
        _dt = dt;
        _sender = sender;
        _logger = logger;
        _audience = audience;
        _snapshot = snapshot;
    }

    public async Task<Result<CustomNotificationCampaignDto>> Handle(CreateCustomNotificationCampaignCommand command, CancellationToken ct)
    {
        if (_promotions.TargetedCampaignsDisabled && CustomNotificationCampaign.IsTargetedAudience(command.AudienceType))
            return Result.Fail<CustomNotificationCampaignDto>("Las campañas segmentadas todavía no están disponibles.");

        try
        {
            if (CustomNotificationCampaign.IsTargetedAudience(command.AudienceType) && !command.SendImmediately)
                return Result.Fail<CustomNotificationCampaignDto>("Las campañas segmentadas solo se pueden enviar ahora.");
            if (command.RequestId is { Length: > 0 } requestId)
            {
                var prior = await _campaigns.GetByRequestIdAsync(requestId, ct);
                if (prior is not null) return Result.Ok(CustomNotificationCampaignMapper.ToDto(prior));
            }
            IReadOnlyList<CustomNotificationAudienceRecipientDto>? recipients = null;
            if (CustomNotificationCampaign.IsTargetedAudience(command.AudienceType))
            {
                if (command.Targeting is null || command.ExpectedRecipients is null ||
                    string.IsNullOrWhiteSpace(command.ExpectedAudienceHash) ||
                    string.IsNullOrWhiteSpace(command.RequestId))
                    return Result.Fail<CustomNotificationCampaignDto>("Revisa y confirma los destinatarios antes de enviar.");
                recipients = await _audience.ResolveTargetedAsync(command.AudienceType, command.Targeting, ct);
                if (recipients.Count == 0 || recipients.Count != command.ExpectedRecipients ||
                    !string.Equals(TargetedAudienceFingerprint.Compute(recipients),
                        command.ExpectedAudienceHash, StringComparison.Ordinal))
                    return Result.Fail<CustomNotificationCampaignDto>("La audiencia cambió. Actualiza la vista previa y confirma de nuevo.");
            }
            var now = _dt.UtcNow;
            var scheduledAt = command.SendImmediately ? null : command.ScheduledAtUtc;
            var campaign = new CustomNotificationCampaign(
                Guid.NewGuid(),
                _tenantContext.RequireTenantId(),
                command.Name,
                command.Title,
                command.ShortMessage,
                command.LongMessage,
                command.AudienceType,
                command.MinimumPoints,
                command.PointsExpiringDaysAhead,
                scheduledAt,
                command.DisplayUntilUtc,
                now,
                command.Targeting is null ? null : JsonSerializer.Serialize(command.Targeting),
                command.CreatedByOperatorId,
                command.RequestId);

            if (recipients is not null)
            {
                var summary = await _audience.PreviewTargetedAsync(command.AudienceType, command.Targeting!, 1, ct);
                if (summary.TotalRecipients != recipients.Count ||
                    !string.Equals(summary.AudienceHash, command.ExpectedAudienceHash, StringComparison.Ordinal))
                    return Result.Fail<CustomNotificationCampaignDto>("La audiencia cambió. Actualiza la vista previa y confirma de nuevo.");
                campaign.SetAudienceSummary(JsonSerializer.Serialize(new CustomCampaignAudienceSummaryDto(
                    summary.MatchedCustomers, summary.TotalRecipients, summary.ExcludedInactive,
                    summary.ExcludedNoConsent, summary.ExcludedWithoutDeviceRegistration,
                    summary.AppleRecipients, summary.GoogleRecipients)));
            }

            await _campaigns.AddAsync(campaign, ct);
            if (recipients is not null)
            {
                var saved = await _snapshot.CreateAsync(campaign, recipients, ct);
                return Result.Ok(CustomNotificationCampaignMapper.ToDto(saved));
            }
            await _uow.SaveChangesAsync(ct);

            _logger.LogInformation(
                "Custom notification campaign {CampaignId} created. Audience={AudienceType}, ScheduledAtUtc={ScheduledAtUtc}, SendImmediately={SendImmediately}.",
                campaign.Id,
                campaign.AudienceType,
                campaign.ScheduledAtUtc,
                command.SendImmediately);

            if (command.SendImmediately)
            {
                var processed = await _sender.Send(new ProcessCustomNotificationCampaignCommand(campaign.Id), ct);
                if (processed.IsFailure)
                    return Result.Fail<CustomNotificationCampaignDto>(processed.Errors);

                var updated = await _campaigns.GetByIdAsync(campaign.Id, ct) ?? campaign;
                return Result.Ok(CustomNotificationCampaignMapper.ToDto(updated));
            }

            return Result.Ok(CustomNotificationCampaignMapper.ToDto(campaign));
        }
        catch (Exception ex)
        {
            return Result.Fail<CustomNotificationCampaignDto>(ex.Message);
        }
    }
}
