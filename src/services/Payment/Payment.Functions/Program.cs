using BuildingBlocks.Functions.Security;
using Payment.Application;
using Payment.Infrastructure;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = FunctionsApplication.CreateBuilder(args);

builder.ConfigureFunctionsWebApplication();
builder.AddServiceDefaults();
builder.AddJwtAuthentication();
builder.Services.AddPaymentApplication();
builder.AddPaymentInfrastructure();

var host = builder.Build();

if (builder.Environment.IsDevelopment())
{
    await host.Services.PreparePaymentDatabaseAsync();
}

await host.RunAsync();
