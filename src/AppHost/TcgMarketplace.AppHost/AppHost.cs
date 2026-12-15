var builder = DistributedApplication.CreateBuilder(args);

// Subir só parte dos serviços quando a máquina não aguenta a stack inteira (cada Function App custa centenas de MB):
// AppHost:Services=identity,catalog,store,inventory (argumento --AppHost:Services=... ou variável AppHost__Services).
// Vazio sobe tudo. Bancos e tópicos continuam declarados; só os Function Apps (e o OpenSearch do Search) ficam de fora.
var selected = (builder.Configuration["AppHost:Services"] ?? string.Empty)
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .ToHashSet(StringComparer.OrdinalIgnoreCase);
string[] knownServices = ["identity", "catalog", "store", "inventory", "search", "cart", "payment", "ordering", "shipping", "notification"];
var unknown = selected.Except(knownServices, StringComparer.OrdinalIgnoreCase).ToArray();
if (unknown.Length > 0)
{
    throw new InvalidOperationException(
        $"AppHost:Services com serviço desconhecido: {string.Join(", ", unknown)}. Válidos: {string.Join(", ", knownServices)}.");
}

bool Runs(string service) => selected.Count == 0 || selected.Contains(service);

// Postgres único com um banco por serviço (ADR 0003).
var postgres = builder.AddPostgres("postgres")
    .WithDataVolume("tcg-marketplace-postgres")
    .WithLifetime(ContainerLifetime.Persistent);

// Service Bus Emulator: um tópico por evento de integração, uma subscription por serviço consumidor (ADR 0004).
// O nome do tópico é o do contrato em kebab-case (BuildingBlocks.Contracts.IntegrationEventTopic).
// O nome do recurso precisa ser único no AppHost; o nome real da subscription é o do serviço consumidor.
var messaging = builder.AddAzureServiceBus("messaging")
    .RunAsEmulator(emulator => emulator.WithLifetime(ContainerLifetime.Persistent));

var cardRegistered = messaging.AddServiceBusTopic("card-registered");
cardRegistered.AddServiceBusSubscription("card-registered-inventory", "inventory");
cardRegistered.AddServiceBusSubscription("card-registered-search", "search");
var shopRegistered = messaging.AddServiceBusTopic("shop-registered");
shopRegistered.AddServiceBusSubscription("shop-registered-inventory", "inventory");
shopRegistered.AddServiceBusSubscription("shop-registered-shipping", "shipping");
var listingUpdated = messaging.AddServiceBusTopic("listing-updated");
listingUpdated.AddServiceBusSubscription("listing-updated-search", "search");
listingUpdated.AddServiceBusSubscription("listing-updated-cart", "cart");

// Checkout (ADR 0014): o Cart publica; o Ordering consome.
messaging.AddServiceBusTopic("checkout-requested")
    .AddServiceBusSubscription("checkout-requested-ordering", "ordering");

// Pagamento (ADR 0015): o Ordering pede, o Payment responde aprovado ou recusado.
messaging.AddServiceBusTopic("payment-requested")
    .AddServiceBusSubscription("payment-requested-payment", "payment");
messaging.AddServiceBusTopic("payment-approved")
    .AddServiceBusSubscription("payment-approved-ordering", "ordering");
messaging.AddServiceBusTopic("payment-failed")
    .AddServiceBusSubscription("payment-failed-ordering", "ordering");

// Reserva de estoque (ADR 0016): o Ordering pede, o Inventory reserva tudo ou nada por 20 minutos.
messaging.AddServiceBusTopic("stock-reservation-requested")
    .AddServiceBusSubscription("stock-reservation-requested-inventory", "inventory");
messaging.AddServiceBusTopic("stock-reserved")
    .AddServiceBusSubscription("stock-reserved-ordering", "ordering");
messaging.AddServiceBusTopic("stock-reservation-rejected")
    .AddServiceBusSubscription("stock-reservation-rejected-ordering", "ordering");

// Fim da saga: o Inventory efetiva ou devolve a reserva (Cart, Shipping e Notification assinam nos PRs deles).
var orderConfirmed = messaging.AddServiceBusTopic("order-confirmed");
orderConfirmed.AddServiceBusSubscription("order-confirmed-inventory", "inventory");
orderConfirmed.AddServiceBusSubscription("order-confirmed-cart", "cart");
orderConfirmed.AddServiceBusSubscription("order-confirmed-shipping", "shipping");
orderConfirmed.AddServiceBusSubscription("order-confirmed-notification", "notification");
var orderCancelled = messaging.AddServiceBusTopic("order-cancelled");
orderCancelled.AddServiceBusSubscription("order-cancelled-inventory", "inventory");
orderCancelled.AddServiceBusSubscription("order-cancelled-cart", "cart");
// Compensação: o Payment estorna a cobrança de um pedido cancelado depois de cobrado.
orderCancelled.AddServiceBusSubscription("order-cancelled-payment", "payment");
orderCancelled.AddServiceBusSubscription("order-cancelled-notification", "notification");
messaging.AddServiceBusTopic("payment-refunded")
    .AddServiceBusSubscription("payment-refunded-notification", "notification");

// Frete e envios (ADR 0017): o Cart guarda a cópia do frete; o despacho avisa o cliente pelo Notification (ADR 0018).
messaging.AddServiceBusTopic("shipping-rate-changed")
    .AddServiceBusSubscription("shipping-rate-changed-cart", "cart");
messaging.AddServiceBusTopic("shipment-shipped")
    .AddServiceBusSubscription("shipment-shipped-notification", "notification");

// Azurite: storage exigido pelo host das Azure Functions e pelo Durable Functions.
var storage = builder.AddAzureStorage("storage")
    .RunAsEmulator(azurite => azurite
        .WithDataVolume("tcg-marketplace-azurite")
        .WithLifetime(ContainerLifetime.Persistent));

// OpenSearch para o serviço Search (modelo de leitura). Segurança desligada: só uso local.
var opensearch = !Runs("search") ? null : builder.AddContainer("opensearch", "opensearchproject/opensearch", "3.10.1")
    .WithEnvironment("discovery.type", "single-node")
    .WithEnvironment("DISABLE_SECURITY_PLUGIN", "true")
    .WithEnvironment("DISABLE_INSTALL_DEMO_CONFIG", "true")
    .WithEnvironment("OPENSEARCH_JAVA_OPTS", "-Xms512m -Xmx512m")
    .WithHttpEndpoint(targetPort: 9200, name: "http")
    .WithVolume("tcg-marketplace-opensearch", "/usr/share/opensearch/data")
    .WithLifetime(ContainerLifetime.Persistent);

// JWT próprio (ADR 0013): chave HS256 gerada na primeira subida e guardada nos segredos do Aspire na máquina
// (~/.aspire/secrets); o Identity assina e a borda de cada serviço valida. A senha do admin de desenvolvimento
// também é gerada e aparece no dashboard, em Parameters.
var jwtSigningKey = builder.AddParameter(
    "jwt-signing-key",
    new GenerateParameterDefault { MinLength = 64, Special = false },
    secret: true,
    persist: true);
var adminPassword = builder.AddParameter(
    "identity-admin-password",
    new GenerateParameterDefault { MinLength = 16, Special = false },
    secret: true,
    persist: true);

var identityDb = postgres.AddDatabase("identitydb");
var identity = !Runs("identity") ? null : builder.AddAzureFunctionsProject("identity-functions", "../../services/Identity/Identity.Functions/Identity.Functions.csproj")
    .WithReference(identityDb)
    .WaitFor(identityDb)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithEnvironment("Identity__AdminPassword", adminPassword)
    .WithHostStorage(storage);

// Serviços: caminhos relativos à pasta do AppHost (Aspire 17).
// Catalog e Store publicam pelo Outbox; o Inventory consome os eventos deles (ADR 0010) e publica os das ofertas;
// o Search consome os do Catalog e do Inventory e mantém o índice no OpenSearch (ADR 0011).
var catalogDb = postgres.AddDatabase("catalogdb");
var catalog = !Runs("catalog") ? null : builder.AddAzureFunctionsProject("catalog-functions", "../../services/Catalog/Catalog.Functions/Catalog.Functions.csproj")
    .WithReference(catalogDb)
    .WaitFor(catalogDb)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithHostStorage(storage);

var storeDb = postgres.AddDatabase("storedb");
var store = !Runs("store") ? null : builder.AddAzureFunctionsProject("store-functions", "../../services/Store/Store.Functions/Store.Functions.csproj")
    .WithReference(storeDb)
    .WaitFor(storeDb)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithHostStorage(storage);

var inventoryDb = postgres.AddDatabase("inventorydb");
var inventory = !Runs("inventory") ? null : builder.AddAzureFunctionsProject("inventory-functions", "../../services/Inventory/Inventory.Functions/Inventory.Functions.csproj")
    .WithReference(inventoryDb)
    .WaitFor(inventoryDb)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithHostStorage(storage);

var searchDb = postgres.AddDatabase("searchdb");
var search = !Runs("search") ? null : builder.AddAzureFunctionsProject("search-functions", "../../services/Search/Search.Functions/Search.Functions.csproj")
    .WithReference(searchDb)
    .WaitFor(searchDb)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithReference(opensearch!.GetEndpoint("http"))
    .WaitFor(opensearch!)
    .WithHostStorage(storage);

// Cart: carrinho do cliente com a cópia das ofertas (ListingUpdated) e o checkout pelo Outbox (ADR 0014).
var cartDb = postgres.AddDatabase("cartdb");
var cart = !Runs("cart") ? null : builder.AddAzureFunctionsProject("cart-functions", "../../services/Cart/Cart.Functions/Cart.Functions.csproj")
    .WithReference(cartDb)
    .WaitFor(cartDb)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithHostStorage(storage);

// Payment: gateway simulado (cartão por token e Pix), uma cobrança por pedido (ADR 0015).
var paymentDb = postgres.AddDatabase("paymentdb");
var payment = !Runs("payment") ? null : builder.AddAzureFunctionsProject("payment-functions", "../../services/Payment/Payment.Functions/Payment.Functions.csproj")
    .WithReference(paymentDb)
    .WaitFor(paymentDb)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithHostStorage(storage);

// Ordering: pedido e saga do checkout com Durable Functions (ADR 0016). O estado da orquestração fica no Azurite.
var orderingDb = postgres.AddDatabase("orderingdb");
var ordering = !Runs("ordering") ? null : builder.AddAzureFunctionsProject("ordering-functions", "../../services/Ordering/Ordering.Functions/Ordering.Functions.csproj")
    .WithReference(orderingDb)
    .WaitFor(orderingDb)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithHostStorage(storage);

// Shipping: frete fixo por loja e um envio por loja de cada pedido confirmado (ADR 0017).
var shippingDb = postgres.AddDatabase("shippingdb");
var shipping = !Runs("shipping") ? null : builder.AddAzureFunctionsProject("shipping-functions", "../../services/Shipping/Shipping.Functions/Shipping.Functions.csproj")
    .WithReference(shippingDb)
    .WaitFor(shippingDb)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithHostStorage(storage);

// Notification: avisos ao cliente sobre o pedido, numa tabela e no log (ADR 0018).
var notificationDb = postgres.AddDatabase("notificationdb");
var notification = !Runs("notification") ? null : builder.AddAzureFunctionsProject("notification-functions", "../../services/Notification/Notification.Functions/Notification.Functions.csproj")
    .WithReference(notificationDb)
    .WaitFor(notificationDb)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithEnvironment("Jwt__SigningKey", jwtSigningKey)
    .WithHostStorage(storage);

var gateway = builder.AddDotnetProject("gateway", "../../Gateway/TcgMarketplace.Gateway/TcgMarketplace.Gateway.csproj")
    .WithExternalHttpEndpoints();
foreach (var service in new[] { identity, catalog, store, inventory, search, cart, payment, ordering, shipping, notification })
{
    if (service is not null)
    {
        gateway.WithReference(service);
    }
}

await builder.Build().RunAsync();
