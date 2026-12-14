namespace LoyaltyCloud.Application.Common.Interfaces;

public interface IMarketingConsentWriter
{
    /// <summary>Stages a verified, explicit choice in the current unit of work.</summary>
    Task RecordAsync(Guid customerId, bool optedIn, string source, CancellationToken ct);
}
