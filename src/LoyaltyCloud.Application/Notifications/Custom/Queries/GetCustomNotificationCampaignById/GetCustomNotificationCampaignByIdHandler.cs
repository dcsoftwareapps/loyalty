using LoyaltyCloud.Application.Notifications.Custom;
using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Common.Results;
using LoyaltyCloud.Domain.Repositories;
using MediatR;

namespace LoyaltyCloud.Application.Notifications.Custom.Queries.GetCustomNotificationCampaignById;

public sealed class GetCustomNotificationCampaignByIdHandler
    : IRequestHandler<GetCustomNotificationCampaignByIdQuery, Result<CustomNotificationCampaignDto>>
{
    private readonly ICustomNotificationCampaignRepository _campaigns;
    private readonly ICustomCampaignHistoryReadService _history;

    public GetCustomNotificationCampaignByIdHandler(ICustomNotificationCampaignRepository campaigns,
        ICustomCampaignHistoryReadService history)
    {
        _campaigns = campaigns;
        _history = history;
    }

    public async Task<Result<CustomNotificationCampaignDto>> Handle(GetCustomNotificationCampaignByIdQuery query, CancellationToken ct)
    {
        try
        {
            var campaign = await _campaigns.GetByIdAsync(query.CampaignId, ct);
            return campaign is null
                ? Result.Fail<CustomNotificationCampaignDto>("Campana personalizada no encontrada.")
                : Result.Ok(CustomNotificationCampaignMapper.ToDto(campaign) with
                {
                    DeliverySummary = (await _history.GetDeliverySummariesAsync([campaign.Id], ct))
                        .GetValueOrDefault(campaign.Id)
                });
        }
        catch (Exception ex)
        {
            return Result.Fail<CustomNotificationCampaignDto>(ex.Message);
        }
    }
}
