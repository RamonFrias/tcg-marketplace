using BuildingBlocks.Functions.Security;
using Ordering.Application;
using Ordering.Infrastructure;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();
builder.AddServiceDefaults();
builder.AddJwtAuthentication();
builder.Services.AddOrderingApplication();
builder.AddOrderingInfrastructure();

var host = builder.Build();

if (builder.Environment.IsDevelopment())
{
    await host.Services.PrepareOrderingDatabaseAsync();
}

await host.RunAsync();
