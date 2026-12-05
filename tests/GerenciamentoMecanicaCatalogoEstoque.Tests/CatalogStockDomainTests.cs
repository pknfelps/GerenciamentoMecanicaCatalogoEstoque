using GerenciamentoMecanicaCatalogoEstoque.Domain.Exceptions;
using GerenciamentoMecanicaCatalogoEstoque.Domain.MechanicalService;
using GerenciamentoMecanicaCatalogoEstoque.Domain.Stock;

namespace GerenciamentoMecanicaCatalogoEstoque.Tests;

public sealed class CatalogStockDomainTests
{
    [Test]
    public void ServicePriceReflectsFractionalHoursAndTheCurrentHourlyRate()
    {
        var service = new MechanicalService("Diagnóstico", 1.25f, 52.80m);
        var id = service.Id;
        Assert.That(service.Price, Is.EqualTo(66.00m));

        service.UpdateHours(1.5f);
        service.UpdatePricePerHour(80.75m);

        Assert.Multiple(() =>
        {
            Assert.That(id, Is.Not.EqualTo(Guid.Empty));
            Assert.That(service.Id, Is.EqualTo(id));
            Assert.That(service.Amount, Is.EqualTo(1));
            Assert.That(service.Price, Is.EqualTo(121.125m));
        });
    }

    [TestCase(0f)]
    [TestCase(-1f)]
    [TestCase(float.NaN)]
    [TestCase(float.PositiveInfinity)]
    public void ServiceRejectsInvalidHoursAtRegistrationAndUpdate(float hours)
    {
        Assert.Throws<DomainValidationException>(() => new MechanicalService("Diagnóstico", hours, 50m));
        var service = new MechanicalService("Diagnóstico", 1.25f, 50m);

        Assert.Throws<DomainValidationException>(() => service.UpdateHours(hours));
        Assert.That(service.Hours, Is.EqualTo(1.25f));
    }

    [TestCase("", 50, 1)]
    [TestCase("Diagnóstico", 0, 1)]
    [TestCase("Diagnóstico", -1, 1)]
    [TestCase("Diagnóstico", 50, 0)]
    public void ServiceRegistrationRejectsInvalidDescriptionPriceOrQuantity(string description, int price, int quantity) =>
        Assert.Throws<DomainValidationException>(() => new MechanicalService(description, 1f, price, quantity));

    [TestCase("", "Marca", 25, 0, 0)]
    [TestCase("Filtro", "", 25, 0, 0)]
    [TestCase("Filtro", "Marca", 0, 0, 0)]
    [TestCase("Filtro", "Marca", -1, 0, 0)]
    [TestCase("Filtro", "Marca", 25, -1, 0)]
    [TestCase("Filtro", "Marca", 25, 0, -1)]
    public void MaterialRegistrationRejectsInvalidFields(string name, string brand, int price, int available, int reserved) =>
        Assert.Throws<DomainValidationException>(() => new Material(Guid.NewGuid(), name, brand, price, available, reserved));

    [Test]
    public void MaterialCanStartOutOfStockAndKeepsItsPriceAfterARejectedUpdate()
    {
        var material = new Material("Filtro", "Marca", 12.50m, 0);
        material.UpdatePrice(16.75m);

        Assert.Throws<DomainBusinessRuleException>(() => material.UpdatePrice(0m));
        Assert.Multiple(() =>
        {
            Assert.That(material.Id, Is.Not.EqualTo(Guid.Empty));
            Assert.That(material.Price, Is.EqualTo(16.75m));
            Assert.That((material.Amount, material.ReservedAmount), Is.EqualTo((0, 0)));
        });
    }

    [Test]
    public void MaterialReservationReleaseAndConsumptionMoveOnlyTheExpectedBalance()
    {
        var material = new Material("Filtro", "Marca", 12.50m, 5);

        material.ReserveAmount(4);
        Assert.That((material.Amount, material.ReservedAmount), Is.EqualTo((1, 4)));

        material.RestoreAmount(1);
        Assert.That((material.Amount, material.ReservedAmount), Is.EqualTo((2, 3)));

        material.ConsumeReservedAmount(3);
        Assert.That((material.Amount, material.ReservedAmount), Is.EqualTo((2, 0)));
    }

    [Test]
    public void InvalidStockMovementsLeaveBothBalancesUnchanged()
    {
        var material = new Material(Guid.NewGuid(), "Filtro", "Marca", 12.50m, 2, 1);

        Assert.Throws<DomainBusinessRuleException>(() => material.ReserveAmount(3));
        Assert.Throws<DomainBusinessRuleException>(() => material.RestoreAmount(2));
        Assert.Throws<DomainBusinessRuleException>(() => material.ConsumeReservedAmount(2));
        Assert.That((material.Amount, material.ReservedAmount), Is.EqualTo((2, 1)));
    }
}
