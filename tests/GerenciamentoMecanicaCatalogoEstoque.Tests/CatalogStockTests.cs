using GerenciamentoMecanica.GatewayTesting;
using GerenciamentoMecanica.Observability;
using GerenciamentoMecanica.SignalTesting;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Dapper;
using GerenciamentoMecanicaCatalogoEstoque.Application.Reservations;
using GerenciamentoMecanicaCatalogoEstoque.Contracts.Responses.Catalog;
using GerenciamentoMecanicaCatalogoEstoque.Contracts.Responses.Stock;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Authentication;
using GerenciamentoMecanicaCatalogoEstoque.Infrastructure.Messaging;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.Tokens;
using Npgsql;
using Testcontainers.PostgreSql;

namespace GerenciamentoMecanicaCatalogoEstoque.Tests;

[NonParallelizable]
public sealed partial class CatalogStockTests
{
    private PostgreSqlContainer? postgres;
    private TestHost host = null!;
    private HttpClient client = null!;
    private string? reviewerTokenFile;
    private string initializerConnectionString = null!;
    private string connectionString = null!;

    [OneTimeSetUp]
    public async Task Initialize()
    {
        var externalConnection = Environment.GetEnvironmentVariable("CATALOG_STOCK_TEST_DB_CONNECTION");
        if (string.IsNullOrWhiteSpace(externalConnection))
        {
            postgres = new PostgreSqlBuilder("postgres:16.15").WithDatabase("catalog_stock_tests").Build();
            await postgres.StartAsync();
            initializerConnectionString = postgres.GetConnectionString();
        }
        else
            initializerConnectionString = externalConnection;

        await using var connection = new NpgsqlConnection(initializerConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        var count = await connection.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM information_schema.tables WHERE table_schema = 'public'", transaction: transaction);
        Assert.That(count, Is.Zero, "Use um database PostgreSQL descartável e vazio.");
        await connection.ExecuteAsync(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Init.sql")),
            transaction: transaction);

        var applicationConnection = Environment.GetEnvironmentVariable("CATALOG_STOCK_TEST_APP_DB_CONNECTION");
        if (postgres is not null)
        {
            await connection.ExecuteAsync("CREATE ROLE mecanica_catalogo_estoque_app NOLOGIN;", transaction: transaction);
            applicationConnection = new NpgsqlConnectionStringBuilder(initializerConnectionString)
            {
                Options = "-c role=mecanica_catalogo_estoque_app"
            }.ConnectionString;
        }

        connectionString = initializerConnectionString;
        if (!string.IsNullOrWhiteSpace(applicationConnection))
        {
            await connection.ExecuteAsync(
                await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "GrantApplicationAccess.sql")),
                transaction: transaction);
            connectionString = applicationConnection;
        }

        await transaction.CommitAsync();
        reviewerTokenFile = Path.GetTempFileName();
        await File.WriteAllTextAsync(reviewerTokenFile, "test-reviewer-token");
        host = new TestHost(connectionString, reviewerTokenFile);
        client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = CreateToken("Mechanic");
        client.SetGatewayUser("Mechanic", Guid.Parse("d6221a66-8114-4d0b-b088-397b8d0d5393"));
    }

    [OneTimeTearDown]
    public async Task DisposeAsync()
    {
        client?.Dispose();
        if (host is not null)
            await host.DisposeAsync();
        if (reviewerTokenFile is not null)
            File.Delete(reviewerTokenFile);
        if (postgres is not null)
            await postgres.DisposeAsync();
    }

    [TestCase("/health/startup", HttpStatusCode.OK)]
    [TestCase("/health/live", HttpStatusCode.OK)]
    [TestCase("/health/ready", HttpStatusCode.ServiceUnavailable)]
    public async Task ProbesDistinguishStartupAndLivenessFromPostgreSqlReadiness(string path, HttpStatusCode expected)
    {
        using var disconnectedHost = new TestHost("Host=127.0.0.1;Port=1;Database=catalog_stock_tests;Username=tests", reviewerTokenFile!);
        using var probeClient = disconnectedHost.CreateClient();
        using var response = await probeClient.GetAsync(path);

        Assert.That(response.StatusCode, Is.EqualTo(expected));
    }

    [Test]
    public async Task ReadinessSucceedsWithTheInitializedSchemaAndApplicationRole()
    {
        using var probeClient = host.CreateClient();
        using var response = await probeClient.GetAsync("/health/ready");

        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    }

    [Test]
    public async Task CatalogAndStockExposeTheirCrudToMechanics()
    {
        using var anonymous = host.CreateClient();
        using var unauthorized = await anonymous.GetAsync("/Catalog");
        Assert.That(unauthorized.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        anonymous.DefaultRequestHeaders.Authorization = CreateToken("Customer");
        anonymous.SetGatewayUser("Customer", Guid.Parse("d6221a66-8114-4d0b-b088-397b8d0d5393"));
        using var forbidden = await anonymous.GetAsync("/Stock");
        Assert.That(forbidden.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        var seededService = (await client.GetFromJsonAsync<ServiceResponse[]>(
            "/Catalog?id=8dcc551f-5c3a-4746-8f51-a18be6107a2f"))!.Single();
        var seededMaterial = (await client.GetFromJsonAsync<MaterialResponse[]>(
            "/Stock?id=b03ae302-a3dc-40ba-a7ce-2430a7f0ee5d"))!.Single();
        Assert.That(seededService.PricePerHour, Is.EqualTo(20m));
        Assert.That(seededMaterial.Price, Is.EqualTo(10.99m));

        var service = await NewServiceAsync();
        using var catalogUpdate = await client.PatchAsJsonAsync($"/Catalog/{service.Id}",
            new { description = service.Description, hours = 3f, pricePerHour = 45m, amount = 1 });
        Assert.That(catalogUpdate.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var updated = (await client.GetFromJsonAsync<ServiceResponse[]>($"/Catalog?id={service.Id}"))!.Single();
        Assert.That((updated.Hours, updated.PricePerHour), Is.EqualTo((3f, 45m)));
        using var catalogDelete = await client.DeleteAsync($"/Catalog/{service.Id}");
        Assert.That(catalogDelete.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(await client.GetFromJsonAsync<ServiceResponse[]>($"/Catalog?id={service.Id}"), Is.Empty);

        var material = await NewMaterialAsync(5);
        using var addition = await client.PostAsJsonAsync($"/Stock/amount/{material.Id}", new { value = 3 });
        Assert.That(addition.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        using var removal = await client.PatchAsJsonAsync($"/Stock/amount/{material.Id}", new { value = 2 });
        Assert.That(removal.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        using var tooMuch = await client.PatchAsJsonAsync($"/Stock/amount/{material.Id}", new { value = 7 });
        Assert.That((int)tooMuch.StatusCode, Is.EqualTo(422));
        using var newPrice = await client.PatchAsJsonAsync($"/Stock/price/{material.Id}", new { value = 24.99m });
        Assert.That(newPrice.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var stock = await StockAsync(material.Id);
        Assert.That((stock.Amount, stock.ReservedAmount, stock.Price), Is.EqualTo((6, 0, 24.99m)));
        using var stockDelete = await client.DeleteAsync($"/Stock/{material.Id}");
        Assert.That(stockDelete.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        Assert.That(await client.GetFromJsonAsync<MaterialResponse[]>($"/Stock?id={material.Id}"), Is.Empty);
    }

    [Test]
    public async Task DuplicateActiveResourcesAreRejected()
    {
        var service = await NewServiceAsync();
        using var duplicateService = await client.PostAsJsonAsync("/Catalog",
            new { description = service.Description, hours = 1, pricePerHour = 10, amount = 1 });
        Assert.That(duplicateService.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
        var material = await NewMaterialAsync(5);
        using var duplicateMaterial = await client.PostAsJsonAsync("/Stock",
            new { name = material.Name, brand = material.Brand, price = 12, amount = 5 });
        Assert.That(duplicateMaterial.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
    }

    [Test]
    public async Task InsufficientStockPreservesAllPreviousItemsAndReplaysTheRejection()
    {
        var first = await NewMaterialAsync(5);
        var second = await NewMaterialAsync(1);
        var order = Guid.NewGuid();
        var initial = Items(materials: [new(first.Id, 2)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(order, initial))).Created, Is.True);

        var rejected = Items(materials: [new(first.Id, 4), new(second.Id, 2)]);
        var failure = await Reserve(r => r.ReplaceAsync(order, rejected));
        Assert.That(failure.Error?.Code, Is.EqualTo("INSUFFICIENT_STOCK"));
        var firstStock = await StockAsync(first.Id);
        Assert.That((firstStock.Amount, firstStock.ReservedAmount), Is.EqualTo((3, 2)));
        var current = await Reserve(r => r.GetAsync(order));
        Assert.That(current!.Materials.Single().Quantity, Is.EqualTo(2));

        using var added = await client.PostAsJsonAsync($"/Stock/amount/{second.Id}", new { value = 2 });
        Assert.That(added.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var replay = await Reserve(r => r.ReplaceAsync(order, rejected));
        Assert.That(replay.Error, Is.EqualTo(failure.Error));
        var retry = await Reserve(r => r.ReplaceAsync(order, rejected with { OperationId = Guid.NewGuid() }));
        Assert.That(retry.Error, Is.Null);
        var secondStock = await StockAsync(second.Id);
        Assert.That((secondStock.Amount, secondStock.ReservedAmount), Is.EqualTo((1, 2)));
    }

    [Test]
    public async Task ExistingItemsKeepTheirReferenceValuesAndNewItemsUseTheirCurrentPrice()
    {
        var service = await NewServiceAsync();
        var material = await NewMaterialAsync(6);
        var other = await NewMaterialAsync(3);
        var order = Guid.NewGuid();
        var initial = Items([new(service.Id, 1)], [new(material.Id, 2)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(order, initial))).Error, Is.Null);

        using var rename = await client.PatchAsJsonAsync($"/Catalog/{service.Id}",
            new { description = UniqueName("Atualizado"), hours = 3, pricePerHour = 200, amount = 1 });
        Assert.That(rename.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        using var repriced = await client.PatchAsJsonAsync($"/Stock/price/{material.Id}", new { value = 200m });
        Assert.That(repriced.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        using var otherPrice = await client.PatchAsJsonAsync($"/Stock/price/{other.Id}", new { value = 99.99m });
        Assert.That(otherPrice.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));

        var revised = Items([new(service.Id, 2)], [new(material.Id, 1), new(other.Id, 2)]);
        var revisedResult = await Reserve(r => r.ReplaceAsync(order, revised));
        Assert.That(revisedResult.Error, Is.Null);
        var current = (await Reserve(r => r.GetAsync(order)))!;
        var reservedService = current.Services.Single();
        Assert.That((reservedService.Quantity, reservedService.Description, reservedService.Hours, reservedService.PricePerHour),
            Is.EqualTo((2, service.Description, 1.25m, service.PricePerHour)));
        Assert.That(current.Materials.Single(x => x.MaterialId == material.Id).UnitPrice, Is.EqualTo(material.Price));
        Assert.That(current.Materials.Single(x => x.MaterialId == other.Id).UnitPrice, Is.EqualTo(99.99m));
    }

    [Test]
    public async Task LockRequiresExactCompositionAndReopeningKeepsReservedStock()
    {
        var material = await NewMaterialAsync(7);
        var order = Guid.NewGuid();
        var initial = Items(materials: [new(material.Id, 2)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(order, initial))).Error, Is.Null);

        var wrong = Items(materials: [new(material.Id, 1)]);
        Assert.That((await Reserve(r => r.LockAsync(order, wrong))).Error?.Code, Is.EqualTo("RESERVATION_ITEMS_MISMATCH"));
        var lockItems = initial with { OperationId = Guid.NewGuid() };
        Assert.That((await Reserve(r => r.LockAsync(order, lockItems))).Reservation?.LockOperationId, Is.EqualTo(lockItems.OperationId));
        Assert.That((await Reserve(r => r.ReplaceAsync(order, wrong with { OperationId = Guid.NewGuid() }))).Error?.Code,
            Is.EqualTo("RESERVATION_LOCKED"));
        var stale = await Reserve(r => r.ReopenAsync(order, Guid.NewGuid(), Guid.NewGuid()));
        Assert.That(stale.Error?.Code, Is.EqualTo("RESERVATION_LOCK_MISMATCH"));

        var reopened = await Reserve(r => r.ReopenAsync(order, Guid.NewGuid(), lockItems.OperationId));
        Assert.That(reopened.Reservation?.Status, Is.EqualTo(ReservationStatus.Editable));
        Assert.That(reopened.Reservation?.LockOperationId, Is.Null);
        Assert.That((await StockAsync(material.Id)).ReservedAmount, Is.EqualTo(2));
        var retriedLock = await Reserve(r => r.LockAsync(order, lockItems));
        Assert.That(retriedLock.Reservation?.Status, Is.EqualTo(ReservationStatus.Locked));
        Assert.That((await Reserve(r => r.GetAsync(order)))?.Status, Is.EqualTo(ReservationStatus.Editable));
    }

    [Test]
    public async Task InactiveItemsCanBeReducedAndReleasedButNotIncreased()
    {
        var material = await NewMaterialAsync(6);
        var service = await NewServiceAsync();
        var order = Guid.NewGuid();
        var initial = Items([new(service.Id, 2)], [new(material.Id, 3)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(order, initial))).Error, Is.Null);
        using var deletedMaterial = await client.DeleteAsync($"/Stock/{material.Id}");
        Assert.That(deletedMaterial.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        using var deletedService = await client.DeleteAsync($"/Catalog/{service.Id}");
        Assert.That(deletedService.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var materialIncrease = Items([new(service.Id, 2)], [new(material.Id, 4)]);
        var serviceIncrease = Items([new(service.Id, 3)], [new(material.Id, 3)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(order, materialIncrease))).Error?.Code, Is.EqualTo("MATERIAL_UNAVAILABLE"));
        Assert.That((await Reserve(r => r.ReplaceAsync(order, serviceIncrease))).Error?.Code, Is.EqualTo("SERVICE_UNAVAILABLE"));

        var reduced = Items([new(service.Id, 1)], [new(material.Id, 2)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(order, reduced))).Error, Is.Null);
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((4, 2)));
        var lockItems = reduced with { OperationId = Guid.NewGuid() };
        Assert.That((await Reserve(r => r.LockAsync(order, lockItems))).Error, Is.Null);
        var operationId = Guid.NewGuid();
        var released = await Reserve(r => r.ReleaseAsync(order, operationId, lockItems.OperationId));
        Assert.That(released.Reservation?.Status, Is.EqualTo(ReservationStatus.Released));
        Assert.That((await Reserve(r => r.ReleaseAsync(order, operationId, lockItems.OperationId))).Error, Is.Null);
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((6, 0)));
        var current = await Reserve(r => r.GetAsync(order));
        Assert.That(current!.Materials.Single().Quantity, Is.EqualTo(2));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task CompletionConsumesReservedQuantityOnce(bool inactivateMaterial)
    {
        var material = await NewMaterialAsync(5);
        var order = Guid.NewGuid();
        var items = Items(materials: [new(material.Id, 2)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(order, items))).Error, Is.Null);
        var lockItems = items with { OperationId = Guid.NewGuid() };
        Assert.That((await Reserve(r => r.LockAsync(order, lockItems))).Error, Is.Null);
        if (inactivateMaterial)
        {
            using var inactive = await client.DeleteAsync($"/Stock/{material.Id}");
            Assert.That(inactive.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        }
        var operationId = Guid.NewGuid();
        var result = await Reserve(r => r.CompleteAsync(order, operationId, lockItems.OperationId));
        Assert.That(result.Reservation?.Status, Is.EqualTo(ReservationStatus.Completed));
        Assert.That((await Reserve(r => r.CompleteAsync(order, operationId, lockItems.OperationId))).Error, Is.Null);
        Assert.That((await Reserve(r => r.CompleteAsync(order, Guid.NewGuid(), lockItems.OperationId))).Error?.StatusCode, Is.EqualTo(409));
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((3, 0)));
    }

    [Test]
    public async Task ServicesOnlyReservationCanBeLockedAndCompleted()
    {
        var service = await NewServiceAsync();
        var unrelatedMaterial = await NewMaterialAsync(5);
        var originalBalance = await StoredBalanceAsync(unrelatedMaterial.Id);
        var order = Guid.NewGuid();
        var items = Items([new(service.Id, 1)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(order, items))).Created, Is.True);
        var lockItems = items with { OperationId = Guid.NewGuid() };
        Assert.That((await Reserve(r => r.LockAsync(order, lockItems))).Error, Is.Null);
        var result = await Reserve(r => r.CompleteAsync(order, Guid.NewGuid(), lockItems.OperationId));
        Assert.That(result.Reservation?.Status, Is.EqualTo(ReservationStatus.Completed));

        var persisted = (await Reserve(r => r.GetAsync(order)))!;
        Assert.Multiple(() =>
        {
            Assert.That(persisted.OrderId, Is.EqualTo(order));
            Assert.That(persisted.Status, Is.EqualTo(ReservationStatus.Completed));
            Assert.That(persisted.Services.Single(),
                Is.EqualTo(new ReservedService(service.Id, 1, service.Description, 1.25m, service.PricePerHour)));
            Assert.That(persisted.Materials, Is.Empty);
        });
        Assert.That(await StoredBalanceAsync(unrelatedMaterial.Id), Is.EqualTo(originalBalance));
    }

    [TestCase(true, ReservationStatus.Completed)]
    [TestCase(false, ReservationStatus.Released)]
    public async Task TerminalReservationsKeepBothReferencesAndTheirOriginalPrices(bool consume, ReservationStatus expected)
    {
        var service = await NewServiceAsync();
        var material = await NewMaterialAsync(5);
        var order = Guid.NewGuid();
        var items = Items([new(service.Id, 1)], [new(material.Id, 2)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(order, items))).Created, Is.True);
        var lockItems = items with { OperationId = Guid.NewGuid() };
        Assert.That((await Reserve(r => r.LockAsync(order, lockItems))).Error, Is.Null);
        var finishId = Guid.NewGuid();
        var result = consume
            ? await Reserve(r => r.CompleteAsync(order, finishId, lockItems.OperationId))
            : await Reserve(r => r.ReleaseAsync(order, finishId, lockItems.OperationId));
        Assert.That(result.Reservation?.Status, Is.EqualTo(expected));

        var persisted = (await Reserve(r => r.GetAsync(order)))!;
        Assert.That(persisted.Status, Is.EqualTo(expected));
        Assert.That(persisted.Services.Single(),
            Is.EqualTo(new ReservedService(service.Id, 1, service.Description, 1.25m, service.PricePerHour)));
        Assert.That(persisted.Materials.Single(),
            Is.EqualTo(new ReservedMaterial(material.Id, 2, material.Name, material.Brand, material.Price)));

        await using var initializer = new NpgsqlConnection(initializerConnectionString);
        var serviceDelete = Assert.ThrowsAsync<PostgresException>(async () =>
            await initializer.ExecuteAsync("DELETE FROM public.catalog WHERE id = @Id", new { service.Id }))!;
        var materialDelete = Assert.ThrowsAsync<PostgresException>(async () =>
            await initializer.ExecuteAsync("DELETE FROM public.stock WHERE id = @Id", new { material.Id }))!;
        Assert.Multiple(() =>
        {
            Assert.That(serviceDelete.SqlState, Is.EqualTo(PostgresErrorCodes.ForeignKeyViolation));
            Assert.That(serviceDelete.ConstraintName, Is.EqualTo("order_reservation_services_service_id_fkey"));
            Assert.That(materialDelete.SqlState, Is.EqualTo(PostgresErrorCodes.ForeignKeyViolation));
            Assert.That(materialDelete.ConstraintName, Is.EqualTo("order_reservation_materials_material_id_fkey"));
        });
    }

    [TestCase("""
        INSERT INTO public.order_reservations (order_id, status) VALUES (@OrderId, 'EDITABLE')
        """, PostgresErrorCodes.UniqueViolation, "order_reservations_pkey")]
    [TestCase("""
        INSERT INTO public.order_reservation_services
        SELECT * FROM public.order_reservation_services WHERE order_id = @OrderId
        """, PostgresErrorCodes.UniqueViolation, "order_reservation_services_pkey")]
    [TestCase("""
        INSERT INTO public.order_reservation_materials
        SELECT * FROM public.order_reservation_materials WHERE order_id = @OrderId
        """, PostgresErrorCodes.UniqueViolation, "order_reservation_materials_pkey")]
    [TestCase("""
        INSERT INTO public.order_reservation_services (order_id, service_id, quantity, description, hours, price_per_hour)
        SELECT @EmptyOrderId, service_id, 0, description, hours, price_per_hour
        FROM public.order_reservation_services WHERE order_id = @OrderId
        """, PostgresErrorCodes.CheckViolation, "order_reservation_services_quantity_check")]
    [TestCase("""
        INSERT INTO public.order_reservation_materials (order_id, material_id, quantity, name, brand, unit_price)
        SELECT @EmptyOrderId, material_id, -1, name, brand, unit_price
        FROM public.order_reservation_materials WHERE order_id = @OrderId
        """, PostgresErrorCodes.CheckViolation, "order_reservation_materials_quantity_check")]
    [TestCase("""
        INSERT INTO public.order_reservation_services (order_id, service_id, quantity, description, hours, price_per_hour)
        SELECT @EmptyOrderId, service_id, quantity, description, 'Infinity'::NUMERIC, price_per_hour
        FROM public.order_reservation_services WHERE order_id = @OrderId
        """, PostgresErrorCodes.CheckViolation, "order_reservation_services_hours_check")]
    [TestCase("""
        INSERT INTO public.order_reservation_materials (order_id, material_id, quantity, name, brand, unit_price)
        SELECT @EmptyOrderId, material_id, quantity, name, brand, 'NaN'::NUMERIC
        FROM public.order_reservation_materials WHERE order_id = @OrderId
        """, PostgresErrorCodes.CheckViolation, "order_reservation_materials_unit_price_check")]
    public async Task ReservationConstraintsRejectInvalidRows(string sql, string sqlState, string constraint)
    {
        var ids = new { OrderId = Guid.NewGuid(), EmptyOrderId = Guid.NewGuid() };
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await connection.ExecuteAsync("""
            INSERT INTO public.order_reservations (order_id, status)
            VALUES (@OrderId, 'EDITABLE'), (@EmptyOrderId, 'EDITABLE');
            INSERT INTO public.order_reservation_services (order_id, service_id, quantity, description, hours, price_per_hour)
            SELECT @OrderId, id, 1, description, hours::NUMERIC, price_per_hour
            FROM public.catalog WHERE id = '8dcc551f-5c3a-4746-8f51-a18be6107a2f';
            INSERT INTO public.order_reservation_materials (order_id, material_id, quantity, name, brand, unit_price)
            SELECT @OrderId, id, 1, name, brand, price
            FROM public.stock WHERE id = 'b03ae302-a3dc-40ba-a7ce-2430a7f0ee5d';
            """, ids, transaction);

        var exception = Assert.ThrowsAsync<PostgresException>(async () =>
            await connection.ExecuteAsync(sql, ids, transaction))!;
        Assert.Multiple(() =>
        {
            Assert.That(exception.SqlState, Is.EqualTo(sqlState));
            Assert.That(exception.ConstraintName, Is.EqualTo(constraint));
        });
    }


    [TestCase(ReservationStatus.Editable, 2, 3, 5, 0)]
    [TestCase(ReservationStatus.Completed, 3, 0, 4, 0)]
    [TestCase(ReservationStatus.Released, 5, 0, 5, 0)]
    public async Task FailureToRecordOperationRollsBackTheReservationAndBothBalances(
        ReservationStatus target, int firstAvailable, int firstReserved, int secondAvailable, int secondReserved)
    {
        var first = await NewMaterialAsync(5);
        var second = await NewMaterialAsync(5);
        var orderId = Guid.NewGuid();
        var initial = Items(materials: [new(first.Id, 2), new(second.Id, 1)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(orderId, initial))).Error, Is.Null);
        var lockItems = initial with { OperationId = Guid.NewGuid() };
        if (target != ReservationStatus.Editable)
            Assert.That((await Reserve(r => r.LockAsync(orderId, lockItems))).Error, Is.Null);

        var original = (await Reserve(r => r.GetAsync(orderId)))!;
        var operationId = Guid.NewGuid();
        var revised = Items(materials: [new(first.Id, 3)]) with { OperationId = operationId };
        Task<ReservationResult> ApplyAsync() => target switch
        {
            ReservationStatus.Editable => Reserve(r => r.ReplaceAsync(orderId, revised)),
            ReservationStatus.Completed => Reserve(r => r.CompleteAsync(orderId, operationId, lockItems.OperationId)),
            ReservationStatus.Released => Reserve(r => r.ReleaseAsync(orderId, operationId, lockItems.OperationId)),
            _ => throw new ArgumentOutOfRangeException(nameof(target))
        };

        // The receipt is written after the reservation and stock changes.
        await using var initializer = new NpgsqlConnection(initializerConnectionString);
        await initializer.ExecuteAsync($"""
            ALTER TABLE public.order_reservation_operations
            ADD CONSTRAINT reject_test_reservation_operation
            CHECK (order_id <> '{orderId:D}'::uuid OR operation_id <> '{operationId:D}'::uuid)
            """);
        const string receipt = """
            SELECT COUNT(*) FROM public.order_reservation_operations
            WHERE order_id = @OrderId AND operation_id = @OperationId
            """;
        var key = new { OrderId = orderId, OperationId = operationId };

        try
        {
            var error = Assert.ThrowsAsync<PostgresException>(async () => await ApplyAsync())!;
            Assert.That(error.SqlState, Is.EqualTo(PostgresErrorCodes.CheckViolation));
            Assert.That(error.ConstraintName, Is.EqualTo("reject_test_reservation_operation"));

            var recovered = (await Reserve(r => r.GetAsync(orderId)))!;
            Assert.Multiple(() =>
            {
                Assert.That(recovered.Status, Is.EqualTo(original.Status));
                Assert.That(recovered.LockOperationId, Is.EqualTo(original.LockOperationId));
                Assert.That(recovered.Materials, Is.EqualTo(original.Materials));
            });
            Assert.That(await StoredBalanceAsync(first.Id), Is.EqualTo((3, 2)));
            Assert.That(await StoredBalanceAsync(second.Id), Is.EqualTo((4, 1)));
            Assert.That(await initializer.ExecuteScalarAsync<long>(receipt, key), Is.Zero);
        }
        finally
        {
            await initializer.ExecuteAsync("""
                ALTER TABLE public.order_reservation_operations DROP CONSTRAINT reject_test_reservation_operation
                """);
        }

        var retried = await ApplyAsync();
        var replayed = await ApplyAsync();
        Assert.That(retried.Reservation?.Status, Is.EqualTo(target));
        Assert.That(replayed.Reservation?.Materials, Is.EqualTo(retried.Reservation?.Materials));
        Assert.That(await StoredBalanceAsync(first.Id), Is.EqualTo((firstAvailable, firstReserved)));
        Assert.That(await StoredBalanceAsync(second.Id), Is.EqualTo((secondAvailable, secondReserved)));
        Assert.That(await initializer.ExecuteScalarAsync<long>(receipt, key), Is.EqualTo(1L));
    }

    [Test]
    public async Task ConcurrentOrdersCannotReserveTheSameAvailableStockTwice()
    {
        var shared = await NewMaterialAsync(5);
        var firstExclusive = await NewMaterialAsync(3);
        var secondExclusive = await NewMaterialAsync(3);
        var firstOrder = Guid.NewGuid();
        var secondOrder = Guid.NewGuid();
        var firstItems = Items(materials: [new(firstExclusive.Id, 2), new(shared.Id, 4)]);
        var secondItems = Items(materials: [new(secondExclusive.Id, 2), new(shared.Id, 4)]);

        var results = await Task.WhenAll(
            Task.Run(() => Reserve(r => r.ReplaceAsync(firstOrder, firstItems))),
            Task.Run(() => Reserve(r => r.ReplaceAsync(secondOrder, secondItems))));

        var winner = results.Single(result => result.Created);
        var loser = results.Single(result => !result.Created);
        Assert.That(winner.Error, Is.Null);
        Assert.That(loser.Error?.Code, Is.EqualTo("INSUFFICIENT_STOCK"));
        Assert.That(await Reserve(r => r.GetAsync(loser.OrderId)), Is.Null);
        Assert.That(await StoredBalanceAsync(shared.Id), Is.EqualTo((1, 4)));
        Assert.That(await StoredBalanceAsync(firstExclusive.Id),
            Is.EqualTo(winner.OrderId == firstOrder ? (1, 2) : (3, 0)));
        Assert.That(await StoredBalanceAsync(secondExclusive.Id),
            Is.EqualTo(winner.OrderId == secondOrder ? (1, 2) : (3, 0)));
    }

    [Test]
    public async Task OperationIdentityUsesCompositionAndRejectsConflictingReuse()
    {
        var first = await NewMaterialAsync(3);
        var second = await NewMaterialAsync(3);
        var order = Guid.NewGuid();
        var initial = Items(materials: [new(first.Id, 2), new(second.Id, 2)]);
        var reversed = initial with { Materials = initial.Materials.Reverse().ToArray() };
        var results = await Task.WhenAll(
            Task.Run(() => Reserve(r => r.ReplaceAsync(order, initial))),
            Task.Run(() => Reserve(r => r.ReplaceAsync(order, reversed))));
        Assert.That(results.All(x => x.Created && x.Error is null), Is.True);

        var conflicting = initial with { Materials = [new(first.Id, 1)] };
        Assert.That((await Reserve(r => r.ReplaceAsync(order, conflicting))).Error?.Code,
            Is.EqualTo("RESERVATION_OPERATION_CONFLICT"));
        Assert.That(await StoredBalanceAsync(first.Id), Is.EqualTo((1, 2)));
        Assert.That(await StoredBalanceAsync(second.Id), Is.EqualTo((1, 2)));
    }

    [Test]
    public async Task EmptyReservationCanBeEditedButCannotBeLocked()
    {
        var order = Guid.NewGuid();
        Assert.That((await Reserve(r => r.LockAsync(order, Items()))).Error?.StatusCode, Is.EqualTo(404));
        var material = await NewMaterialAsync(3);
        var repeated = Items(materials: [new(material.Id, 1), new(material.Id, 1)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(order, repeated))).Error?.StatusCode, Is.EqualTo(400));
        Assert.That((await Reserve(r => r.ReplaceAsync(order, Items()))).Created, Is.True);
        Assert.That((await Reserve(r => r.LockAsync(order, Items()))).Error?.StatusCode, Is.EqualTo(409));
    }

    [TestCase(ReservationSignalKind.Complete, ReservationStatus.Completed, "ReservationCompleted", 3, 0)]
    [TestCase(ReservationSignalKind.Release, ReservationStatus.Released, "ReservationReleased", 5, 0)]
    [TestCase(ReservationSignalKind.Reopen, ReservationStatus.Editable, "ReservationReopened", 3, 2)]
    [TestCase(ReservationSignalKind.Compensate, ReservationStatus.Editable, "ReservationCompensated", 3, 2)]
    public async Task IncomingSignalCommitsMovementOperationAndConfirmationTogether(ReservationSignalKind kind,
        ReservationStatus expectedStatus, string expectedType, int available, int reserved)
    {
        var material = await NewMaterialAsync(5);
        var order = Guid.NewGuid();
        var items = Items(materials: [new(material.Id, 2)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(order, items))).Error, Is.Null);
        var lockItems = items with { OperationId = Guid.NewGuid() };
        Assert.That((await Reserve(r => r.LockAsync(order, lockItems))).Error, Is.Null);

        var (incomingType, timestampField) = kind switch
        {
            ReservationSignalKind.Complete => ("RepairCompleted", "completed_at"),
            ReservationSignalKind.Release => ("QuoteRejected", "decided_at"),
            ReservationSignalKind.Reopen => ("QuoteChangesRequested", "decided_at"),
            ReservationSignalKind.Compensate => ("CompensateQuote", "closed_at"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        var body = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["message_id"] = Guid.NewGuid(),
            ["message_type"] = incomingType,
            ["schema_version"] = 1,
            ["order_id"] = order,
            ["quote_version"] = 2,
            ["lock_operation_id"] = lockItems.OperationId,
            [timestampField] = DateTimeOffset.UtcNow
        });
        var signal = ReservationSqsMessage.Read(body).ToSignal();
        Assert.That(signal.Kind, Is.EqualTo(kind));
        await using var database = new NpgsqlConnection(initializerConnectionString);
        await database.ExecuteAsync(
            $"ALTER TABLE reservation_outbox ADD CONSTRAINT reject_test_reservation CHECK (order_id <> '{order:D}'::uuid)");
        try
        {
            var error = Assert.ThrowsAsync<PostgresException>(async () => await Reserve(r => r.ApplySignalAsync(signal)))!;
            Assert.That(error.ConstraintName, Is.EqualTo("reject_test_reservation"));
            Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((3, 2)));
            Assert.That((await Reserve(r => r.GetAsync(order)))?.Status, Is.EqualTo(ReservationStatus.Locked));
            Assert.That(await database.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM order_reservation_operations WHERE order_id = @Order AND operation_id = @MessageId",
                new { Order = order, signal.MessageId }), Is.Zero);
            Assert.That(await database.ExecuteScalarAsync<long>(
                "SELECT COUNT(*) FROM reservation_outbox WHERE order_id = @Order", new { Order = order }), Is.Zero);
        }
        finally
        {
            await database.ExecuteAsync("ALTER TABLE reservation_outbox DROP CONSTRAINT reject_test_reservation");
        }

        var result = await Reserve(r => r.ApplySignalAsync(signal));
        Assert.That(result.Reservation?.Status, Is.EqualTo(expectedStatus));
        Assert.That((await Reserve(r => r.ApplySignalAsync(signal))).Error, Is.Null);
        Assert.That((await Reserve(r => r.ApplySignalAsync(signal with { QuoteVersion = 3 }))).Error?.StatusCode, Is.EqualTo(409));
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((available, reserved)));
        Assert.That(await database.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM order_reservation_operations WHERE order_id = @Order AND operation_id = @MessageId",
            new { Order = order, signal.MessageId }), Is.EqualTo(1));
        var confirmation = await database.QuerySingleAsync<(Guid Id, string Payload)>(
            "SELECT message_id, payload::text FROM reservation_outbox WHERE order_id = @Order", new { Order = order });
        using var payload = JsonDocument.Parse(confirmation.Payload);
        var json = payload.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(json.GetProperty("message_id").GetGuid(), Is.EqualTo(confirmation.Id));
            Assert.That(confirmation.Id, Is.Not.EqualTo(signal.MessageId));
            Assert.That(json.GetProperty("message_type").GetString(), Is.EqualTo(expectedType));
            Assert.That(json.GetProperty("schema_version").GetInt32(), Is.EqualTo(1));
            Assert.That(json.GetProperty("quote_version").GetInt32(), Is.EqualTo(signal.QuoteVersion));
            Assert.That(json.GetProperty("order_id").GetGuid(), Is.EqualTo(order));
            Assert.That(json.GetProperty("lock_operation_id").GetGuid(), Is.EqualTo(signal.LockOperationId));
            var hasOutcome = json.TryGetProperty("outcome", out var outcome);
            Assert.That(hasOutcome, Is.EqualTo(kind == ReservationSignalKind.Compensate));
            if (hasOutcome)
                Assert.That(outcome.GetString(), Is.EqualTo("REOPENED"));
        });
    }

    [TestCase("RepairCompleted", "completed_at", "ReservationCompleted", ReservationStatus.Completed, 3, 0, false)]
    [TestCase("RepairCompleted", "completed_at", "ReservationCompleted", ReservationStatus.Completed, 5, 0, true)]
    [TestCase("QuoteRejected", "decided_at", "ReservationReleased", ReservationStatus.Released, 5, 0, false)]
    [TestCase("QuoteChangesRequested", "decided_at", "ReservationReopened", ReservationStatus.Editable, 3, 2, false)]
    [TestCase("CompensateQuote", "closed_at", "ReservationCompensated", ReservationStatus.Editable, 3, 2, false)]
    [Category("AwsEmulator")]
    public async Task InboxWaitsForTheMatchingLockAndAppliesTheStockEffectOnce(string messageType, string timestampField,
        string confirmationType, ReservationStatus expectedStatus, int available, int reserved, bool servicesOnly)
    {
        await using var transport = await SagaInboxTransport.OpenAsync("catalogo-estoque");
        using var inbox = new SqsInbox(transport.Client, new("local-catalog-stock"),
            host.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<SqsInbox>.Instance);
        var material = await NewMaterialAsync(5);
        var order = Guid.NewGuid();
        var service = servicesOnly ? await NewServiceAsync() : null;
        var items = servicesOnly ? Items(services: [new(service!.Id, 2)]) : Items(materials: [new(material.Id, 2)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(order, items))).Error, Is.Null);
        var lockItems = items with { OperationId = Guid.NewGuid() };
        var messageId = Guid.NewGuid();

        string Event(Guid id) => JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["message_id"] = id,
            ["message_type"] = messageType,
            ["schema_version"] = 1,
            ["order_id"] = order,
            ["quote_version"] = 1,
            ["lock_operation_id"] = lockItems.OperationId,
            [timestampField] = DateTimeOffset.UtcNow
        });

        var body = Event(messageId);
        Task<bool> Poll() => inbox.PollOnceAsync(transport.QueueUrl, 1, default);
        await using var database = new NpgsqlConnection(initializerConnectionString);
        async Task<long> Confirmations() => await database.ExecuteScalarAsync<long>(
            "SELECT count(*) FROM reservation_outbox WHERE order_id = @Order", new { Order = order });

        await transport.SendAsync(body);
        Assert.That(await Poll(), Is.True);
        Assert.That(await Confirmations(), Is.Zero);
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo(servicesOnly ? (5, 0) : (3, 2)));
        Assert.That((await Reserve(r => r.LockAsync(order, lockItems))).Error, Is.Null);
        Assert.That(await Poll(), Is.True);
        Assert.That(await Poll(), Is.False);
        var confirmation = await database.QuerySingleAsync<(Guid Id, string Payload)>(
            "SELECT message_id, payload::text FROM reservation_outbox WHERE order_id = @Order", new { Order = order });
        using var payload = JsonDocument.Parse(confirmation.Payload);
        Assert.That(payload.RootElement.GetProperty("message_type").GetString(), Is.EqualTo(confirmationType));
        Assert.That(payload.RootElement.GetProperty("lock_operation_id").GetGuid(), Is.EqualTo(lockItems.OperationId));
        Assert.That(payload.RootElement.GetProperty("quote_version").GetInt32(), Is.EqualTo(1));
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((available, reserved)));

        var replayId = messageType == "CompensateQuote" ? messageId : Guid.NewGuid();
        await transport.SendAsync(Event(replayId));
        Assert.That(await Poll(), Is.True);
        Assert.That(await Poll(), Is.False);
        await transport.VerifyRedriveAsync(body, messageId, Poll);
        Assert.That(await Confirmations(), Is.EqualTo(1));
        Assert.That(await database.QuerySingleAsync<Guid>(
            "SELECT message_id FROM reservation_outbox WHERE order_id = @Order", new { Order = order }), Is.EqualTo(confirmation.Id));
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((available, reserved)));
        var reservation = await Reserve(r => r.GetAsync(order));
        Assert.That(reservation?.Status, Is.EqualTo(expectedStatus));
        Assert.That(reservation?.LockOperationId, Is.EqualTo(expectedStatus == ReservationStatus.Editable ? null : lockItems.OperationId));
        if (servicesOnly)
        {
            Assert.That(reservation!.Materials, Is.Empty);
            Assert.That(reservation.Services.Select(item => (item.ServiceId, item.Quantity)), Is.EqualTo(new[] { (service!.Id, 2) }));
        }
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task AbsentReservationIsConfirmedOnlyWhenReservedStockIsFullyAccountedFor(bool inconsistent)
    {
        using var signals = new SignalRecording();
        var material = await NewMaterialAsync(5);
        var otherOrder = Guid.NewGuid();
        Assert.That((await Reserve(r => r.ReplaceAsync(otherOrder, Items(materials: [new(material.Id, 1)])))).Error, Is.Null);
        var order = Guid.NewGuid();
        var signal = new ReservationSignal(Guid.NewGuid(), order, ReservationSignalKind.Compensate, 2, Guid.NewGuid());

        await using var database = new NpgsqlConnection(initializerConnectionString);
        if (inconsistent)
        {
            var items = Items(materials: [new(material.Id, 2)]);
            Assert.That((await Reserve(r => r.ReplaceAsync(order, items))).Error, Is.Null);
            Assert.That((await Reserve(r => r.LockAsync(order, items with { OperationId = signal.LockOperationId }))).Error, Is.Null);
            await database.ExecuteAsync("""
                DELETE FROM order_reservation_materials WHERE order_id = @Order;
                DELETE FROM order_reservations WHERE order_id = @Order;
                """, new { Order = order });

            try
            {
                Assert.That((await Reserve(r => r.ApplySignalAsync(signal))).Error?.Code,
                    Is.EqualTo("RESERVATION_STOCK_UNRECONCILED"));
                Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((2, 3)));
                Assert.That(await database.ExecuteScalarAsync<int>(
                    "SELECT count(*) FROM reservation_outbox WHERE order_id = @Order", new { Order = order }), Is.Zero);
                Assert.That(await database.ExecuteScalarAsync<int>(
                    "SELECT count(*) FROM order_reservation_operations WHERE order_id = @Order AND operation_id = @MessageId",
                    new { Order = order, signal.MessageId }), Is.Zero);
            }
            finally
            {
                // Reconcile the intentionally orphaned fixture; the still-active other order holds one unit.
                await database.ExecuteAsync("UPDATE stock SET amount = 4, reserved_amount = 1 WHERE id = @Id",
                    new { material.Id });
            }
        }

        Assert.That(signals.Count(OperationSignals.Events, "reservation.compensate", "compensated"), Is.Zero);
        var results = await Task.WhenAll(Reserve(r => r.ApplySignalAsync(signal)), Reserve(r => r.ApplySignalAsync(signal)));
        Assert.That(results.All(result => result.Error is null && result.Reservation is null), Is.True);
        Assert.That(await Reserve(r => r.GetAsync(order)), Is.Null);
        Assert.That(signals.Count(OperationSignals.Events, "reservation.compensate", "compensated"), Is.EqualTo(1));
        signals.Evidence("reservation-compensation-replayed-" + inconsistent);
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((4, 1)));
        var confirmation = await database.QuerySingleAsync<(Guid Id, string Payload)>(
            "SELECT message_id, payload::text FROM reservation_outbox WHERE order_id = @Order", new { Order = order });
        using var payload = JsonDocument.Parse(confirmation.Payload);
        var message = payload.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(message.GetProperty("message_id").GetGuid(), Is.EqualTo(confirmation.Id));
            Assert.That(message.GetProperty("message_type").GetString(), Is.EqualTo("ReservationCompensated"));
            Assert.That(message.GetProperty("order_id").GetGuid(), Is.EqualTo(order));
            Assert.That(message.GetProperty("lock_operation_id").GetGuid(), Is.EqualTo(signal.LockOperationId));
            Assert.That(message.GetProperty("quote_version").GetInt32(), Is.EqualTo(signal.QuoteVersion));
            Assert.That(message.GetProperty("outcome").GetString(), Is.EqualTo("ABSENT"));
        });
    }

    [Test]
    public async Task CompensationForAHistoricalLockDoesNotTouchTheCurrentLock()
    {
        var material = await NewMaterialAsync(5);
        var order = Guid.NewGuid();
        var items = Items(materials: [new(material.Id, 2)]);
        Assert.That((await Reserve(r => r.ReplaceAsync(order, items))).Error, Is.Null);
        var oldLock = Guid.NewGuid();
        Assert.That((await Reserve(r => r.LockAsync(order, items with { OperationId = oldLock }))).Error, Is.Null);
        Assert.That((await Reserve(r => r.ReopenAsync(order, Guid.NewGuid(), oldLock))).Error, Is.Null);
        var currentLock = Guid.NewGuid();
        Assert.That((await Reserve(r => r.LockAsync(order, items with { OperationId = currentLock }))).Error, Is.Null);

        var signal = new ReservationSignal(Guid.NewGuid(), order, ReservationSignalKind.Compensate, 1, oldLock);
        var result = await Reserve(r => r.ApplySignalAsync(signal));
        Assert.That(result.Error?.Code, Is.EqualTo("RESERVATION_LOCK_MISMATCH"));
        var current = (await Reserve(r => r.GetAsync(order)))!;
        Assert.That(current.Status, Is.EqualTo(ReservationStatus.Locked));
        Assert.That(current.LockOperationId, Is.EqualTo(currentLock));
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((3, 2)));
        await using var database = new NpgsqlConnection(initializerConnectionString);
        Assert.That(await database.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM reservation_outbox WHERE order_id = @Order", new { Order = order }), Is.Zero);
        Assert.That(await database.ExecuteScalarAsync<int>(
            "SELECT count(*) FROM order_reservation_operations WHERE order_id = @Order AND operation_id = @MessageId",
            new { Order = order, signal.MessageId }), Is.Zero);
    }

    private async Task<ServiceResponse> NewServiceAsync()
    {
        var description = UniqueName("Serviço");
        using var response = await client.PostAsJsonAsync("/Catalog", new { description, hours = 1.25f, pricePerHour = 52.9m, amount = 1 });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        return (await client.GetFromJsonAsync<ServiceResponse[]>("/Catalog?description=" + Uri.EscapeDataString(description)))!.Single();
    }

    private async Task<MaterialResponse> NewMaterialAsync(int amount)
    {
        var name = UniqueName("Material");
        using var response = await client.PostAsJsonAsync("/Stock", new { name, brand = "Teste", price = 13.79m, amount });
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        return (await client.GetFromJsonAsync<MaterialResponse[]>("/Stock?name=" + Uri.EscapeDataString(name)))!.Single();
    }

    private async Task<MaterialResponse> StockAsync(Guid id) =>
        (await client.GetFromJsonAsync<MaterialResponse[]>($"/Stock?id={id}"))!.Single();

    private async Task<(int Amount, int Reserved)> StoredBalanceAsync(Guid id)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        return await connection.QuerySingleAsync<(int, int)>(
            "SELECT amount, reserved_amount FROM stock WHERE id = @Id", new { Id = id });
    }

    private async Task<T> Reserve<T>(Func<IReservations, Task<T>> useCase)
    {
        using var scope = host.Services.CreateScope();
        return await useCase(scope.ServiceProvider.GetRequiredService<IReservations>());
    }

    private static ReservationItems Items(ItemQuantity[]? services = null, ItemQuantity[]? materials = null) =>
        new(Guid.NewGuid(), services ?? [], materials ?? []);

    private static string UniqueName(string prefix)
    {
        var suffix = Guid.NewGuid().ToString("N")
            .Select(character => char.IsDigit(character) ? (char)('g' + character - '0') : character);
        return prefix + " " + new string(suffix.ToArray());
    }

    private static AuthenticationHeaderValue CreateToken(string role)
    {
        var credentials = new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(TestHost.Key)),
            SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(TestHost.Issuer, TestHost.Audience, [new Claim(ClaimTypes.Role, role)],
            expires: DateTime.UtcNow.AddMinutes(30), signingCredentials: credentials);
        return new("Bearer", new JwtSecurityTokenHandler().WriteToken(token));
    }

    private sealed class TestHost(string connection, string reviewerTokenFile) : WebApplicationFactory<Program>
    {
        internal const string Key = "catalog-tests-only-key-with-at-least-32-characters";
        internal const string Issuer = "catalog-tests";
        internal const string Audience = "catalog-tests";

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.ConfigureServices(services => services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, GerenciamentoMecanica.GatewayTesting.GatewayTestListener>());
            builder.UseSetting("ConnectionStrings:DefaultConnection", connection);
            builder.UseSetting("Jwt:Key", Key);
            builder.UseSetting("Jwt:Issuer", Issuer);
            builder.UseSetting("Jwt:Audience", Audience);
            builder.UseSetting("WorkloadIdentity:ReviewerTokenFile", reviewerTokenFile);
            builder.ConfigureServices(services =>
            {
                services.AddScoped<IInboxHandler, ReservationInboxHandler>();
                services.AddHttpClient(TokenReviewer.ClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => new ReservationReviewStub());
            });
        }
    }
}
