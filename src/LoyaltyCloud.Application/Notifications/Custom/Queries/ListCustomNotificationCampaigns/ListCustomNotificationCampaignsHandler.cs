using LoyaltyCloud.Application.Notifications.Custom;
using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Common.Results;
using LoyaltyCloud.Domain.Repositories;
using MediatR;

namespace LoyaltyCloud.Application.Notifications.Custom.Queries.ListCustomNotificationCampaigns;

public sealed class ListCustomNotificationCampaignsHandler
    : IRequestHandler<ListCustomNotificationCampaignsQuery, Result<IReadOnlyList<CustomNotificationCampaignDto>>>
{
    private readonly ICustomNotificationCampaignRepository _campaigns;
    private readonly ICustomCampaignHistoryReadService _history;

    public ListCustomNotificationCampaignsHandler(ICustomNotificationCampaignRepository campaigns,
        ICustomCampaignHistoryReadService history)
    {
        _campaigns = campaigns;
        _history = history;
    }

    public async Task<Result<IReadOnlyList<CustomNotificationCampaignDto>>> Handle(
        ListCustomNotificationCampaignsQuery query,
        CancellationToken ct)
    {
        try
        {
            var rows = await _campaigns.ListAsync(query.Status, query.Take, ct);
            var summaries = await _history.GetDeliverySummariesAsync(rows.Select(x => x.Id).ToArray(), ct);
            return Result.Ok<IReadOnlyList<CustomNotificationCampaignDto>>(rows.Select(row =>
                CustomNotificationCampaignMapper.ToDto(row) with
                { DeliverySummary = summaries.GetValueOrDefault(row.Id) }).ToList());
        }
        catch (Exception ex)
        {
            return Result.Fail<IReadOnlyList<CustomNotificationCampaignDto>>(ex.Message);
        }
    }
}
