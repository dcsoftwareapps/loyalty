using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Domain.Enums;

namespace LoyaltyCloud.Tests.Integration.Fakes;

/// <summary>APN que solo cuenta llamadas — los tests pueden inspeccionarlas.</summary>
public sealed class FakeApnService : IApnService
{
    public List<(string Token, PassUpdateReason Reason)> Calls { get; } = new();
    public bool FailSends { get; set; }
    public ApnPushResult? NextResult { get; set; }
    public Func<Task>? OnSendAsync { get; set; }

    public async Task<ApnPushResult> SendPassUpdateAsync(string pushToken, PassUpdateReason reason, CancellationToken ct = default)
    {
        Calls.Add((pushToken, reason));
        if (OnSendAsync is not null) await OnSendAsync();
        if (FailSends)
            return ApnPushResult.Transient(500, "Fake APNs failure.");

        return NextResult ?? ApnPushResult.Accepted(200);
    }
}
