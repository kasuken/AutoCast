using AutoCast.Infrastructure.DependencyInjection;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddAutoCastObservability(builder.Configuration, "AutoCast.Workers");

var host = builder.Build();
await host.RunAsync();
