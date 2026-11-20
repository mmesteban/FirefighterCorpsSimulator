using FireSim.Api.Contracts;
using FireSim.Api.Services;
using FireSim.Core.Models;
using FireSim.Terrain.Geo;

namespace FireSim.Api.Endpoints
{
    public static class GridEndpoints
    {
        public static IEndpointRouteBuilder MapGridEndpoints(this IEndpointRouteBuilder app)
        {
            app.MapGet("/api/fuels", () => FuelCatalog.All.OrderBy(f => f.Id).Select(f => f.ToDto()))
                .WithName("ListFuels");

            var grids = app.MapGroup("/api/grids");
            grids.MapPost("/", CreateGrid).WithName("CreateGrid");
            grids.MapGet("/{id}", GetGrid).WithName("GetGrid");
            grids.MapDelete("/{id}", (string id, ExpiringStore<StoredGrid> store) =>
                store.Remove(id) ? Results.NoContent() : Results.NotFound());
            return app;
        }

        private static async Task<IResult> CreateGrid(CreateGridRequest body, TerrainService terrain,
            ExpiringStore<StoredGrid> store, ILoggerFactory loggers, CancellationToken ct)
        {
            GridRequest request;
            try
            {
                request = new GridRequest(new GeoPoint(body.Latitude, body.Longitude), body.Width, body.Height, body.CellSizeMeters);
            }
            catch (ArgumentOutOfRangeException ex)
            {
                return Validation.Problem(ex.ParamName ?? "request", ex.Message.Split(" (Parameter")[0]);
            }

            try
            {
                var grid = await terrain.BuildAsync(request, body.Source, ct);
                var stored = new StoredGrid(grid, body.Source);
                string id = store.Add(stored);
                return Results.Created($"/api/grids/{id}", stored.ToResponse(id));
            }
            catch (Exception ex) when (ex is HttpRequestException or InvalidDataException or NotSupportedException)
            {
                loggers.CreateLogger(nameof(GridEndpoints)).LogWarning(ex, "Terrain download failed for {Request}", request);
                return Results.Problem(title: "Terrain data unavailable",
                    detail: "Could not read elevation or land-cover data for this area: " + ex.Message,
                    statusCode: StatusCodes.Status502BadGateway);
            }
        }

        private static IResult GetGrid(string id, ExpiringStore<StoredGrid> store) =>
            store.TryGet(id, out var stored) ? Results.Ok(stored.ToResponse(id)) : Results.NotFound();
    }
}
