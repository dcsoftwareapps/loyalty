using LoyaltyCloud.Application.Notifications.Custom;
using LoyaltyCloud.Application.Notifications.Custom.Commands.CancelCustomNotificationCampaign;
using LoyaltyCloud.Application.Notifications.Custom.Commands.CreateCustomNotificationCampaign;
using LoyaltyCloud.Application.Notifications.Custom.Commands.SendCustomNotificationCampaign;
using LoyaltyCloud.Application.Notifications.Custom.Queries.GetCustomNotificationCampaignById;
using LoyaltyCloud.Application.Notifications.Custom.Queries.ListCustomNotificationCampaigns;
using LoyaltyCloud.Application.Notifications.Custom.Queries.PreviewCustomNotificationAudience;
using LoyaltyCloud.Domain.Enums;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Infrastructure.Persistence;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;

namespace LoyaltyCloud.API.Controllers;

[ApiController]
[Route("api/custom-notification-campaigns")]
[Produces("application/json")]
public sealed class CustomNotificationCampaignsController : ControllerBase
{
    private readonly ISender _sender;
    private readonly AppDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly ICustomNotificationAudienceReadService _audience;
    private readonly IPromotionalNotificationPolicy _promotions;

    public CustomNotificationCampaignsController(ISender sender, AppDbContext db,
        ITenantContext tenant, ICustomNotificationAudienceReadService audience, IPromotionalNotificationPolicy promotions)
    {
        _sender = sender;
        _db = db;
        _tenant = tenant;
        _audience = audience;
        _promotions = promotions;
    }

    private async Task<bool> CanManageAsync(CancellationToken ct)
    {
        var operatorId = Request.Headers["X-Operator-Id"].ToString();
        if (string.IsNullOrWhiteSpace(operatorId)) return false;
        return await _db.TenantAdminUsers.AsNoTracking().AnyAsync(x =>
            x.TenantId == _tenant.RequireTenantId() && x.NormalizedUsername == operatorId.ToUpperInvariant()
            && x.IsActive && x.Role == TenantUserRole.Admin, ct);
    }

    private IActionResult NotAllowed() => StatusCode(StatusCodes.Status403Forbidden,
        new ProblemDetails { Title = "Acceso restringido", Detail = "Sólo un administrador activo puede gestionar estos mensajes." });

    private IActionResult TargetingUnavailable() => BadRequest(new ProblemDetails
        { Title = "Campañas segmentadas", Detail = "Las campañas segmentadas todavía no están disponibles." });

    [HttpPost("recipients/search")]
    public async Task<IActionResult> SearchRecipients([FromBody] SearchTargetedRecipientsRequest body, CancellationToken ct)
    {
        if (_promotions.TargetedCampaignsDisabled) return TargetingUnavailable();
        if (!await CanManageAsync(ct)) return NotAllowed();
        if (body.Targeting is null)
            return BadRequest(new ProblemDetails { Title = "Filtros de clientes", Detail = "Indica los filtros de búsqueda." });
        try { return Ok(await _audience.BrowseTargetedAsync(body.Targeting, body.Page, body.PageSize, ct)); }
        catch (ArgumentException ex) { return BadRequest(new ProblemDetails { Title = "Filtros de clientes", Detail = ex.Message }); }
    }

    [HttpPost("preview")]
    [ProducesResponseType(typeof(CustomNotificationAudiencePreviewDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Preview([FromBody] PreviewCustomNotificationAudienceRequest body, CancellationToken ct)
    {
        if (_promotions.TargetedCampaignsDisabled && CustomNotificationCampaign.IsTargetedAudience(body.AudienceType))
            return TargetingUnavailable();
        if (CustomNotificationCampaign.IsTargetedAudience(body.AudienceType) && !await CanManageAsync(ct)) return NotAllowed();
        var result = await _sender.Send(new PreviewCustomNotificationAudienceQuery(
            body.AudienceType,
            body.MinimumPoints,
            body.PointsExpiringDaysAhead,
            body.SampleSize ?? 25,
            body.Targeting), ct);

        if (result.IsFailure)
            return BadRequest(new ProblemDetails { Title = "Preview de audiencia", Detail = result.Error });

        return Ok(result.Value);
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<CustomNotificationCampaignDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List(
        [FromQuery] CustomNotificationCampaignStatus? status = null,
        [FromQuery] int take = 100,
        CancellationToken ct = default)
    {
        var result = await _sender.Send(new ListCustomNotificationCampaignsQuery(status, take), ct);
        if (result.IsFailure)
            return BadRequest(new ProblemDetails { Title = "Campanas personalizadas", Detail = result.Error });

        return Ok(result.Value);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(CustomNotificationCampaignDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new GetCustomNotificationCampaignByIdQuery(id), ct);
        if (result.IsFailure)
            return NotFound(new ProblemDetails { Title = "Campana personalizada no encontrada", Detail = result.Error });

        return Ok(result.Value);
    }

    [HttpPost]
    [ProducesResponseType(typeof(CustomNotificationCampaignDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create([FromBody] CustomNotificationCampaignRequest body, CancellationToken ct)
    {
        if (_promotions.TargetedCampaignsDisabled && CustomNotificationCampaign.IsTargetedAudience(body.AudienceType))
            return TargetingUnavailable();
        if (CustomNotificationCampaign.IsTargetedAudience(body.AudienceType) && !await CanManageAsync(ct)) return NotAllowed();
        var result = await _sender.Send(new CreateCustomNotificationCampaignCommand(
            body.Name,
            body.Title,
            body.ShortMessage,
            body.LongMessage,
            body.AudienceType,
            body.MinimumPoints,
            body.PointsExpiringDaysAhead,
            body.ScheduledAtUtc,
            body.DisplayUntilUtc,
            body.SendImmediately,
            body.Targeting,
            body.ExpectedRecipients,
            body.ExpectedAudienceHash,
            body.RequestId,
            Request.Headers["X-Operator-Id"].ToString()), ct);

        if (result.IsFailure)
            return BadRequest(new ProblemDetails { Title = "Crear campana personalizada", Detail = result.Error });

        return CreatedAtAction(nameof(GetById), new { id = result.Value.Id }, result.Value);
    }

    [HttpPost("{id:guid}/send")]
    [ProducesResponseType(typeof(CustomNotificationCampaignProcessingDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Send(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new SendCustomNotificationCampaignCommand(id), ct);
        if (result.IsFailure)
            return BadRequest(new ProblemDetails { Title = "Enviar campana personalizada", Detail = result.Error });

        return Ok(result.Value);
    }

    [HttpPut("{id:guid}/cancel")]
    [ProducesResponseType(typeof(CustomNotificationCampaignDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Cancel(Guid id, CancellationToken ct)
    {
        var result = await _sender.Send(new CancelCustomNotificationCampaignCommand(id), ct);
        if (result.IsFailure)
            return BadRequest(new ProblemDetails { Title = "Cancelar campana personalizada", Detail = result.Error });

        return Ok(result.Value);
    }

    public sealed record PreviewCustomNotificationAudienceRequest(
        string AudienceType,
        int? MinimumPoints,
        int? PointsExpiringDaysAhead,
        int? SampleSize,
        TargetedAudienceCriteria? Targeting = null);

    public sealed record SearchTargetedRecipientsRequest(TargetedAudienceCriteria Targeting, int Page = 1, int PageSize = 25);

    public sealed record CustomNotificationCampaignRequest(
        string Name,
        string Title,
        string ShortMessage,
        string LongMessage,
        string AudienceType,
        int? MinimumPoints,
        int? PointsExpiringDaysAhead,
        DateTime? ScheduledAtUtc,
        DateTime DisplayUntilUtc,
        bool SendImmediately,
        TargetedAudienceCriteria? Targeting = null,
        int? ExpectedRecipients = null,
        string? ExpectedAudienceHash = null,
        string? RequestId = null);
}
