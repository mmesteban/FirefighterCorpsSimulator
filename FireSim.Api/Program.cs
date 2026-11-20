using System.Text.Json.Serialization;
using FireSim.Api;
using FireSim.Api.Endpoints;
using FireSim.Api.Services;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<ApiOptions>(builder.Configuration.GetSection(ApiOptions.SectionName));
var apiOptions = builder.Configuration.GetSection(ApiOptions.SectionName).Get<ApiOptions>() ?? new ApiOptions();

builder.Services.ConfigureHttpJsonOptions(o =>
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));

builder.Services.AddProblemDetails();
builder.Services.AddResponseCompression(o =>
{
    // Grid and frame payloads are large numeric arrays and compress well. Responses carry no
    // secrets, so compression over HTTPS is safe here.
    o.EnableForHttps = true;
    o.Providers.Add<BrotliCompressionProvider>();
    o.Providers.Add<GzipCompressionProvider>();
});
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.WithOrigins(apiOptions.AllowedOrigins).AllowAnyHeader().AllowAnyMethod()));

builder.Services.AddHttpClient(TerrainService.HttpClientName, c =>
{
    c.DefaultRequestHeaders.UserAgent.ParseAdd("FireSim.Terrain/0.1");
    c.Timeout = TimeSpan.FromSeconds(60);
});
builder.Services.AddSingleton<TerrainService>();
builder.Services.AddSingleton(sp =>
{
    var o = sp.GetRequiredService<IOptions<ApiOptions>>().Value;
    return new ExpiringStore<StoredGrid>(TimeSpan.FromMinutes(o.GridIdleMinutes), o.MaxStoredGrids);
});
builder.Services.AddSingleton(sp =>
{
    var o = sp.GetRequiredService<IOptions<ApiOptions>>().Value;
    return new ExpiringStore<SimulationSession>(TimeSpan.FromMinutes(o.SimulationIdleMinutes), o.MaxStoredSimulations);
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseResponseCompression();
app.UseCors();

app.MapGet("/api/health", () => Results.Ok(new { status = "ok" }));
app.MapGridEndpoints();
app.MapSimulationEndpoints();

app.Run();

/// <summary>Exposed for WebApplicationFactory in the integration tests.</summary>
public partial class Program;
