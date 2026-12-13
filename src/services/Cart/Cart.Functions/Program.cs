using BuildingBlocks.Functions.Security;
using Cart.Application;
using Cart.Infrastructure;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();
builder.AddServiceDefaults();
builder.AddJwtAuthentication();
builder.Services.AddCartApplication();
builder.AddCartInfrastructure();

var host = builder.Build();

if (builder.Environment.IsDevelopment())
{
    await host.Services.PrepareCartDatabaseAsync();
}

await host.RunAsync();
