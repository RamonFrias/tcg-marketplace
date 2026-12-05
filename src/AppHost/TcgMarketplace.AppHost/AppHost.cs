var builder = DistributedApplication.CreateBuilder(args);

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
messaging.AddServiceBusTopic("shop-registered")
    .AddServiceBusSubscription("shop-registered-inventory", "inventory");
messaging.AddServiceBusTopic("listing-updated")
    .AddServiceBusSubscription("listing-updated-search", "search");

// Azurite: storage exigido pelo host das Azure Functions e pelo Durable Functions.
var storage = builder.AddAzureStorage("storage")
    .RunAsEmulator(azurite => azurite
        .WithDataVolume("tcg-marketplace-azurite")
        .WithLifetime(ContainerLifetime.Persistent));

// OpenSearch para o serviço Search (modelo de leitura). Segurança desligada: só uso local.
var opensearch = builder.AddContainer("opensearch", "opensearchproject/opensearch", "3.10.1")
    .WithEnvironment("discovery.type", "single-node")
    .WithEnvironment("DISABLE_SECURITY_PLUGIN", "true")
    .WithEnvironment("DISABLE_INSTALL_DEMO_CONFIG", "true")
    .WithEnvironment("OPENSEARCH_JAVA_OPTS", "-Xms512m -Xmx512m")
    .WithHttpEndpoint(targetPort: 9200, name: "http")
    .WithVolume("tcg-marketplace-opensearch", "/usr/share/opensearch/data")
    .WithLifetime(ContainerLifetime.Persistent);

// Serviços: caminhos relativos à pasta do AppHost (Aspire 17).
// Catalog e Store publicam pelo Outbox; o Inventory consome os eventos deles (ADR 0010) e publica os das ofertas;
// o Search consome os do Catalog e do Inventory e mantém o índice no OpenSearch (ADR 0011).
var catalogDb = postgres.AddDatabase("catalogdb");
var catalog = builder.AddAzureFunctionsProject("catalog-functions", "../../services/Catalog/Catalog.Functions/Catalog.Functions.csproj")
    .WithReference(catalogDb)
    .WaitFor(catalogDb)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithHostStorage(storage);

var storeDb = postgres.AddDatabase("storedb");
var store = builder.AddAzureFunctionsProject("store-functions", "../../services/Store/Store.Functions/Store.Functions.csproj")
    .WithReference(storeDb)
    .WaitFor(storeDb)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithHostStorage(storage);

var inventoryDb = postgres.AddDatabase("inventorydb");
var inventory = builder.AddAzureFunctionsProject("inventory-functions", "../../services/Inventory/Inventory.Functions/Inventory.Functions.csproj")
    .WithReference(inventoryDb)
    .WaitFor(inventoryDb)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithHostStorage(storage);

var searchDb = postgres.AddDatabase("searchdb");
var search = builder.AddAzureFunctionsProject("search-functions", "../../services/Search/Search.Functions/Search.Functions.csproj")
    .WithReference(searchDb)
    .WaitFor(searchDb)
    .WithReference(messaging)
    .WaitFor(messaging)
    .WithReference(opensearch.GetEndpoint("http"))
    .WaitFor(opensearch)
    .WithHostStorage(storage);

builder.AddDotnetProject("gateway", "../../Gateway/TcgMarketplace.Gateway/TcgMarketplace.Gateway.csproj")
    .WithExternalHttpEndpoints()
    .WithReference(catalog)
    .WithReference(store)
    .WithReference(inventory)
    .WithReference(search);

await builder.Build().RunAsync();
