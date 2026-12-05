using BuildingBlocks.Functions.Security;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Store.Application;
using Store.Infrastructure;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();
builder.AddServiceDefaults();
builder.AddJwtAuthentication();
builder.Services.AddStoreApplication();
builder.AddStoreInfrastructure();

var host = builder.Build();

if (builder.Environment.IsDevelopment())
{
    await host.Services.PrepareStoreDatabaseAsync();
}

await host.RunAsync();
