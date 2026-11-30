using LoyaltyCloud.Application.Customers.Commands.JoinCustomer;
using LoyaltyCloud.Application.Customers.Commands.RegisterCustomer;
using LoyaltyCloud.Application.Common.Interfaces;
using LoyaltyCloud.Common.Results;
using LoyaltyCloud.Domain.Entities;
using LoyaltyCloud.Domain.Repositories;
using MediatR;
using Moq;
using Xunit;
using static LoyaltyCloud.Tests.Application.HandlerTestHelpers;

namespace LoyaltyCloud.Tests.Application;

public sealed class JoinCustomerHandlerTests
{
    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("   ")]
    public async Task Handle_without_phone_never_looks_up_a_phone_or_recovers_on_failure(string? phone)
    {
        var customers = new Mock<ICustomerRepository>(MockBehavior.Strict);
        var cards = new Mock<ILoyaltyCardRepository>(MockBehavior.Strict);
        var sender = new Mock<ISender>();
        sender.Setup(s => s.Send(It.Is<RegisterCustomerCommand>(c => c.Phone == null), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail<RegisterCustomerResponse>("Registro no disponible."));
        var handler = new JoinCustomerHandler(customers.Object, cards.Object, sender.Object,
            Mock.Of<IMarketingConsentWriter>(), Mock.Of<IUnitOfWork>());
        var result = await handler.Handle(new JoinCustomerCommand("Ana", "Lopez", phone), CancellationToken.None);
        Assert.True(result.IsFailure);
        Assert.Equal("Registro no disponible.", result.Error);
        customers.VerifyNoOtherCalls();
        cards.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Handle_ShouldRecoverExistingCustomer_WhenRegisterHitsConcurrentPhoneDuplicateAndNameMatches()
    {
        var customer = new Customer(
            Guid.NewGuid(),
            KBeautyTenantId,
            "José García",
            "phone-6461234567@loyaltycloud.local",
            Customer.BirthdayNotCaptured,
            Now,
            "6461234567");
        var card = NewCard(customer.Id, "KB-EXISTING1");

        var customers = new Mock<ICustomerRepository>();
        customers.SetupSequence(r => r.GetByNormalizedPhoneAsync("6461234567", It.IsAny<CancellationToken>()))
            .ReturnsAsync((Customer?)null)
            .ReturnsAsync(customer);

        var cards = new Mock<ILoyaltyCardRepository>();
        cards.Setup(r => r.GetByCustomerIdAsync(customer.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(card);

        var sender = new Mock<ISender>();
        sender.Setup(s => s.Send(It.IsAny<RegisterCustomerCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Result.Fail<RegisterCustomerResponse>("Ya existe un cliente con ese telefono en el tenant actual."));

        var handler = new JoinCustomerHandler(customers.Object, cards.Object, sender.Object,
            Mock.Of<IMarketingConsentWriter>(), Mock.Of<IUnitOfWork>());

        var result = await handler.Handle(new JoinCustomerCommand("Jose", "Garcia", "(646) 123-4567"), CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.True(result.Value.AlreadyExists);
        Assert.Equal(customer.Id, result.Value.CustomerId);
        Assert.Equal(card.SerialNumber, result.Value.SerialNumber);
        Assert.Contains("Ya tienes una tarjeta", result.Value.Message);
    }

    [Fact]
    public async Task Handle_ShouldRejectExistingPhone_WhenNameDoesNotMatch()
    {
        var customer = new Customer(
            Guid.NewGuid(),
            KBeautyTenantId,
            "Daniel Chavez",
            "phone-6461234567@loyaltycloud.local",
            Customer.BirthdayNotCaptured,
            Now,
            "6461234567");

        var customers = new Mock<ICustomerRepository>();
        customers.Setup(r => r.GetByNormalizedPhoneAsync("6461234567", It.IsAny<CancellationToken>()))
            .ReturnsAsync(customer);

        var cards = new Mock<ILoyaltyCardRepository>();
        var sender = new Mock<ISender>();
        var handler = new JoinCustomerHandler(customers.Object, cards.Object, sender.Object,
            Mock.Of<IMarketingConsentWriter>(), Mock.Of<IUnitOfWork>());

        var result = await handler.Handle(new JoinCustomerCommand("Danny", "Chavez", "6461234567"), CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Equal("Este número de teléfono ya está registrado.", result.Error);
        cards.Verify(r => r.GetByCustomerIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        sender.Verify(s => s.Send(It.IsAny<RegisterCustomerCommand>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Existing_customer_explicit_opt_in_is_recorded_after_identity_match()
    {
        var customer = new Customer(Guid.NewGuid(), KBeautyTenantId, "José García",
            "phone-6461234567@loyaltycloud.local", Customer.BirthdayNotCaptured, Now, "6461234567");
        var customers = new Mock<ICustomerRepository>();
        customers.Setup(x => x.GetByNormalizedPhoneAsync("6461234567", It.IsAny<CancellationToken>()))
            .ReturnsAsync(customer);
        var cards = new Mock<ILoyaltyCardRepository>();
        cards.Setup(x => x.GetByCustomerIdAsync(customer.Id, It.IsAny<CancellationToken>()))
            .ReturnsAsync(NewCard(customer.Id, "KB-EXISTING-OPT-IN"));
        var consent = new Mock<IMarketingConsentWriter>();
        var uow = new Mock<IUnitOfWork>();
        var handler = new JoinCustomerHandler(customers.Object, cards.Object, Mock.Of<ISender>(),
            consent.Object, uow.Object);

        var result = await handler.Handle(new JoinCustomerCommand("Jose", "Garcia", "6461234567",
            MarketingConsentOptIn: true), CancellationToken.None);

        Assert.True(result.IsSuccess);
        consent.Verify(x => x.RecordAsync(customer.Id, true, "public-join-existing",
            It.IsAny<CancellationToken>()), Times.Once);
        uow.Verify(x => x.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
