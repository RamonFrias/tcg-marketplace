using BuildingBlocks.Functions.Security;
using Shipping.Application;
using Shipping.Infrastructure;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();
builder.AddServiceDefaults();
builder.AddJwtAuthentication();
builder.Services.AddShippingApplication();
builder.AddShippingInfrastructure();

var host = builder.Build();

if (builder.Environment.IsDevelopment())
{
    await host.Services.PrepareShippingDatabaseAsync();
}

await host.RunAsync();
