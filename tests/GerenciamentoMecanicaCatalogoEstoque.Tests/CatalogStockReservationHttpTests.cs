using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

namespace GerenciamentoMecanicaCatalogoEstoque.Tests;

public sealed partial class CatalogStockTests
{
    [Test]
    public async Task ReservationHttpReplaysCreationAfterAnAdjustmentAndRejectsDifferentData()
    {
        var orderId = Guid.NewGuid();
        var path = $"/internal/reservations/{orderId:D}";
        var material = await NewMaterialAsync(5);
        var first = new { operation_id = Guid.NewGuid(), services = Array.Empty<object>(),
            materials = new[] { new { material_id = material.Id, quantity = 2 } } };
        var adjusted = new { operation_id = Guid.NewGuid(), services = first.services,
            materials = new[] { new { material_id = material.Id, quantity = 3 } } };

        using var orders = ServiceClient("os");
        using var creation = await orders.PutAsJsonAsync(path, first);
        Assert.That(creation.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(creation.Headers.Location?.AbsolutePath, Is.EqualTo(path));
        var original = await ReadBodyAsync(creation);
        Assert.Multiple(() =>
        {
            Assert.That(original.GetProperty("order_id").GetGuid(), Is.EqualTo(orderId));
            Assert.That(original.GetProperty("operation_id").GetGuid(), Is.EqualTo(first.operation_id));
            Assert.That(original.GetProperty("status").GetString(), Is.EqualTo("EDITABLE"));
            Assert.That(original.GetProperty("services").GetArrayLength(), Is.Zero);
            Assert.That(original.GetProperty("materials")[0].GetProperty("material_id").GetGuid(), Is.EqualTo(material.Id));
            Assert.That(original.GetProperty("materials")[0].GetProperty("quantity").GetInt32(), Is.EqualTo(2));
        });

        using var adjustment = await orders.PutAsJsonAsync(path, adjusted);
        Assert.That(adjustment.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await ReadBodyAsync(adjustment)).GetProperty("materials")[0].GetProperty("quantity").GetInt32(),
            Is.EqualTo(3));
        using var conflict = await orders.PutAsJsonAsync(path,
            new { first.operation_id, adjusted.services, adjusted.materials });
        await ExpectProblemAsync(conflict, HttpStatusCode.Conflict, "RESERVATION_OPERATION_CONFLICT");

        using var replay = await orders.PutAsJsonAsync(path, first);
        Assert.That(replay.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That((await ReadBodyAsync(replay)).GetRawText(), Is.EqualTo(original.GetRawText()));
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((2, 3)));

        using var removal = await orders.PutAsJsonAsync(path,
            new { operation_id = Guid.NewGuid(), services = Array.Empty<object>(), materials = Array.Empty<object>() });
        Assert.That(removal.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var empty = await ReadBodyAsync(removal);
        Assert.That(empty.GetProperty("materials").GetArrayLength(), Is.Zero);
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((5, 0)));
    }

    [Test]
    public async Task ReservationHttpLocksConfirmedCompositionAndReturnsReferencePricesToReaders()
    {
        var orderId = Guid.NewGuid();
        var path = $"/internal/reservations/{orderId:D}";
        var lockPath = path + "/lock";
        var service = await NewServiceAsync();
        var material = await NewMaterialAsync(4);
        var items = new { operation_id = Guid.NewGuid(), services = new[] { new { service_id = service.Id, quantity = 1 } },
            materials = new[] { new { material_id = material.Id, quantity = 2 } } };
        var locking = new { operation_id = Guid.NewGuid(), items.services, items.materials };

        using var orders = ServiceClient("os");
        using var payment = ServiceClient("pagamento");
        using var compositor = ServiceClient("compositor");
        using var absent = await payment.GetAsync(path);
        await ExpectProblemAsync(absent, HttpStatusCode.NotFound, "RESERVATION_NOT_FOUND");
        using var lockAbsent = await orders.PostAsJsonAsync(
            $"/internal/reservations/{Guid.NewGuid():D}/lock", locking);
        await ExpectProblemAsync(lockAbsent, HttpStatusCode.NotFound, "RESERVATION_NOT_FOUND");

        using var creation = await orders.PutAsJsonAsync(path, items);
        Assert.That(creation.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var mismatch = await orders.PostAsJsonAsync(lockPath,
            new { operation_id = Guid.NewGuid(), items.services, materials = Array.Empty<object>() });
        await ExpectProblemAsync(mismatch, HttpStatusCode.Conflict, "RESERVATION_ITEMS_MISMATCH");

        using var editable = await payment.GetAsync(path);
        Assert.That(editable.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await ReadBodyAsync(editable)).GetProperty("lock_operation_id").ValueKind, Is.EqualTo(JsonValueKind.Null));

        using var locked = await orders.PostAsJsonAsync(lockPath, locking);
        Assert.That(locked.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var confirmation = await ReadBodyAsync(locked);
        Assert.That(confirmation.GetProperty("lock_operation_id").GetGuid(), Is.EqualTo(locking.operation_id));
        Assert.That(confirmation.GetProperty("status").GetString(), Is.EqualTo("LOCKED"));

        using var lockedReplay = await orders.PostAsJsonAsync(lockPath, locking);
        Assert.That(lockedReplay.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That((await ReadBodyAsync(lockedReplay)).GetRawText(), Is.EqualTo(confirmation.GetRawText()));
        using var lockedEdit = await orders.PutAsJsonAsync(path,
            new { operation_id = Guid.NewGuid(), items.services, items.materials });
        await ExpectProblemAsync(lockedEdit, HttpStatusCode.Conflict, "RESERVATION_LOCKED");

        using var result = await compositor.GetAsync(path);
        Assert.That(result.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var current = await ReadBodyAsync(result);
        var readService = current.GetProperty("services")[0];
        var readMaterial = current.GetProperty("materials")[0];
        Assert.Multiple(() =>
        {
            Assert.That(current.GetProperty("order_id").GetGuid(), Is.EqualTo(orderId));
            Assert.That(current.GetProperty("status").GetString(), Is.EqualTo("LOCKED"));
            Assert.That(current.GetProperty("lock_operation_id").GetGuid(), Is.EqualTo(locking.operation_id));
            Assert.That(readService.GetProperty("description").GetString(), Is.EqualTo(service.Description));
            Assert.That(readService.GetProperty("hours").GetDecimal(), Is.EqualTo(1.25m));
            Assert.That(readService.GetProperty("price_per_hour").GetDecimal(), Is.EqualTo(service.PricePerHour));
            Assert.That(readMaterial.GetProperty("name").GetString(), Is.EqualTo(material.Name));
            Assert.That(readMaterial.GetProperty("brand").GetString(), Is.EqualTo(material.Brand));
            Assert.That(readMaterial.GetProperty("unit_price").GetDecimal(), Is.EqualTo(material.Price));
        });

        using var anonymous = host.CreateClient();
        using var unauthenticated = await anonymous.GetAsync(path);
        Assert.That(unauthenticated.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        using var user = await client.GetAsync(path);
        Assert.That(user.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        using var unexpectedReader = await orders.GetAsync(path);
        Assert.That(unexpectedReader.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        using var invalidWriter = await compositor.PutAsJsonAsync(path, items);
        Assert.That(invalidWriter.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        using var invalidLocker = await payment.PostAsJsonAsync(lockPath, locking);
        Assert.That(invalidLocker.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task ReservationHttpKeepsTheOriginalBusinessRejectionAfterStockChanges()
    {
        var path = $"/internal/reservations/{Guid.NewGuid():D}";
        var material = await NewMaterialAsync(1);
        var desired = new { operation_id = Guid.NewGuid(), services = Array.Empty<object>(),
            materials = new[] { new { material_id = material.Id, quantity = 2 } } };

        using var orders = ServiceClient("os");
        using var rejected = await orders.PutAsJsonAsync(path, desired);
        var firstProblem = await ExpectProblemAsync(rejected, HttpStatusCode.UnprocessableEntity, "INSUFFICIENT_STOCK");
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((1, 0)));
        using var restock = await client.PostAsJsonAsync($"/Stock/amount/{material.Id:D}", new { value = 2 });
        Assert.That(restock.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var replay = await orders.PutAsJsonAsync(path, desired);
        var replayed = await ExpectProblemAsync(replay, HttpStatusCode.UnprocessableEntity, "INSUFFICIENT_STOCK");
        Assert.That(replayed.GetProperty("detail").GetString(), Is.EqualTo(firstProblem.GetProperty("detail").GetString()));
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((3, 0)));

        using var newAttempt = await orders.PutAsJsonAsync(path,
            new { operation_id = Guid.NewGuid(), desired.services, desired.materials });
        Assert.That(newAttempt.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        Assert.That(await StoredBalanceAsync(material.Id), Is.EqualTo((1, 2)));
    }

    [TestCase("{")]
    [TestCase("""{"operation_id":"d854c222-27dd-4057-9d31-269e587cf0d9","services":[]}""")]
    [TestCase("""{"operation_id":"d854c222-27dd-4057-9d31-269e587cf0d9","services":[],"materials":[null]}""")]
    [TestCase("""{"operation_id":"d854c222-27dd-4057-9d31-269e587cf0d9","services":[],"materials":[{"material_id":"b03ae302-a3dc-40ba-a7ce-2430a7f0ee5d","quantity":0}]}""")]
    [TestCase("""{"operation_id":"d854c222-27dd-4057-9d31-269e587cf0d9","services":[],"materials":[{"material_id":"b03ae302-a3dc-40ba-a7ce-2430a7f0ee5d","quantity":1},{"material_id":"b03ae302-a3dc-40ba-a7ce-2430a7f0ee5d","quantity":2}]}""")]
    public async Task ReservationHttpReportsInvalidInput(string json)
    {
        using var orders = ServiceClient("os");
        using var request = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await orders.PutAsync($"/internal/reservations/{Guid.NewGuid():D}", request);
        await ExpectProblemAsync(response, HttpStatusCode.BadRequest, "INVALID_RESERVATION_ITEMS");

        using var compositor = ServiceClient("compositor");
        using var invalidId = await compositor.GetAsync("/internal/reservations/invalid-uuid");
        await ExpectProblemAsync(invalidId, HttpStatusCode.BadRequest, "INVALID_ORDER_ID");
    }

    [Test]
    public async Task ReservationHttpAcceptsAServiceOnlyLockAndRejectsAnEmptyOne()
    {
        var orderId = Guid.NewGuid();
        var path = $"/internal/reservations/{orderId:D}";
        var service = await NewServiceAsync();
        using var orders = ServiceClient("os");
        using var payment = ServiceClient("pagamento");
        var empty = new { operation_id = Guid.NewGuid(), services = Array.Empty<object>(), materials = Array.Empty<object>() };

        using var created = await orders.PutAsJsonAsync(path, empty);
        Assert.That(created.StatusCode, Is.EqualTo(HttpStatusCode.Created));
        using var rejected = await orders.PostAsJsonAsync(path + "/lock",
            new { operation_id = Guid.NewGuid(), empty.services, empty.materials });
        await ExpectProblemAsync(rejected, HttpStatusCode.Conflict, "RESERVATION_ITEMS_MISMATCH");

        var services = new[] { new { service_id = service.Id, quantity = 2 } };
        using var adjusted = await orders.PutAsJsonAsync(path,
            new { operation_id = Guid.NewGuid(), services, empty.materials });
        Assert.That(adjusted.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        var locking = new { operation_id = Guid.NewGuid(), services, empty.materials };
        using var response = await orders.PostAsJsonAsync(path + "/lock", locking);
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK));

        using var snapshot = await payment.GetAsync(path);
        Assert.That(snapshot.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        var confirmed = await ReadBodyAsync(snapshot);
        Assert.Multiple(() =>
        {
            Assert.That(confirmed.GetProperty("status").GetString(), Is.EqualTo("LOCKED"));
            Assert.That(confirmed.GetProperty("lock_operation_id").GetGuid(), Is.EqualTo(locking.operation_id));
            Assert.That(confirmed.GetProperty("services")[0].GetProperty("service_id").GetGuid(), Is.EqualTo(service.Id));
            Assert.That(confirmed.GetProperty("services")[0].GetProperty("quantity").GetInt32(), Is.EqualTo(2));
            Assert.That(confirmed.GetProperty("materials").GetArrayLength(), Is.Zero);
        });
    }

    private HttpClient ServiceClient(string caller)
    {
        var result = host.CreateClient();
        result.DefaultRequestHeaders.Authorization = new("Bearer", ReservationReviewStub.Tokens[caller]);
        return result;
    }

    private static async Task<JsonElement> ExpectProblemAsync(
        HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.That(response.StatusCode, Is.EqualTo(status));
        Assert.That(response.Content.Headers.ContentType?.MediaType, Is.EqualTo("application/problem+json"));
        var problem = await ReadBodyAsync(response);
        Assert.That(problem.GetProperty("status").GetInt32(), Is.EqualTo((int)status));
        Assert.That(problem.GetProperty("code").GetString(), Is.EqualTo(code));
        return problem;
    }

    private static async Task<JsonElement> ReadBodyAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>();

    private sealed class ReservationReviewStub : HttpMessageHandler
    {
        private static readonly string[] Callers = ["os", "pagamento", "compositor"];
        internal static readonly IReadOnlyDictionary<string, string> Tokens = Callers
            .ToDictionary(caller => caller, caller => WorkloadAuthorizationTests.CreateToken(caller));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var json = await request.Content!.ReadFromJsonAsync<JsonElement>(cancellationToken);
            var token = json.GetProperty("spec").GetProperty("token").GetString();
            var caller = Callers.Single(account => Tokens[account] == token);
            return new HttpResponseMessage(HttpStatusCode.Created)
            {
                Content = JsonContent.Create(new
                {
                    status = new
                    {
                        authenticated = true,
                        audiences = new[] { "mecanica:catalogo-estoque" },
                        user = new { username = $"system:serviceaccount:{caller}:{caller}" }
                    }
                })
            };
        }
    }
}
