using Microsoft.Extensions.Options;
using SimonFleet.Simulator;

var builder = Host.CreateApplicationBuilder(args);

builder.Services
    .AddOptions<SimulatorOptions>()
    .BindConfiguration(SimulatorOptions.Section)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpClient(SimulatorWorker.HttpClientName, (provider, client) =>
{
    var options = provider.GetRequiredService<IOptions<SimulatorOptions>>().Value;
    client.BaseAddress = new Uri(options.ApiBaseUrl);
    client.Timeout = TimeSpan.FromSeconds(10);
    client.DefaultRequestHeaders.Add("X-Device-Key", options.DeviceKey);
});
builder.Services.AddHostedService<SimulatorWorker>();

await builder.Build().RunAsync();
