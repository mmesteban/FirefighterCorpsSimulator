using FireSim.Api.Contracts;
using FireSim.Api.Services;
using FireSim.Core.Models;
using FireSim.Core.Services;
using Microsoft.Extensions.Options;

namespace FireSim.Api.Endpoints
{
    public static class SimulationEndpoints
    {
        public static IEndpointRouteBuilder MapSimulationEndpoints(this IEndpointRouteBuilder app)
        {
            var sims = app.MapGroup("/api/simulations");
            sims.MapPost("/", Create).WithName("CreateSimulation");
            sims.MapGet("/{id}", Get).WithName("GetSimulation");
            sims.MapPost("/{id}/ignitions", Ignite).WithName("Ignite");
            sims.MapPost("/{id}/step", Step).WithName("Step");
            sims.MapDelete("/{id}", (string id, ExpiringStore<SimulationSession> store) =>
                store.Remove(id) ? Results.NoContent() : Results.NotFound());
            return app;
        }

        private static IResult Create(CreateSimulationRequest body, ExpiringStore<StoredGrid> grids,
            ExpiringStore<SimulationSession> sims)
        {
            if (string.IsNullOrWhiteSpace(body.GridId) || !grids.TryGet(body.GridId, out var stored))
                return Validation.Problem("gridId", "Unknown or expired grid id. Generate the grid again.");

            var weather = body.Weather ?? new WeatherDto();
            if (Validation.CheckWeather(weather) is { } weatherError)
                return Validation.Problem("weather", weatherError);

            var simulation = stored.Grid.ToSimulation(new WeatherState(
                weather.WindSpeedKmh,
                WindCalculator.FromMeteorologicalDegrees(weather.WindFromDegrees),
                weather.TemperatureCelsius,
                weather.HumidityPercent));

            if (Validation.CheckCells(body.Ignitions, simulation.Map) is { } cellError)
                return Validation.Problem("ignitions", cellError);

            var session = new SimulationSession(body.GridId, simulation, weather);
            FrameDto frame;
            lock (session.Gate)
            {
                foreach (var c in body.Ignitions ?? [])
                    simulation.FireEngine.Ignite(simulation.Map.Cells[c.X, c.Y]);
                frame = session.CaptureFrame();
            }

            string id = sims.Add(session);
            return Results.Created($"/api/simulations/{id}", session.ToResponse(id, frame));
        }

        /// <summary>Full snapshot. Also resets the delta baseline, so use it to (re)synchronise a client.</summary>
        private static IResult Get(string id, ExpiringStore<SimulationSession> sims)
        {
            if (!sims.TryGet(id, out var session)) return Results.NotFound();
            lock (session.Gate)
                return Results.Ok(session.ToResponse(id, session.CaptureFrame()));
        }

        private static IResult Ignite(string id, IgniteRequest body, ExpiringStore<SimulationSession> sims)
        {
            if (!sims.TryGet(id, out var session)) return Results.NotFound();
            var map = session.Simulation.Map;
            if (body.Cells is null || body.Cells.Length == 0)
                return Validation.Problem("cells", "Give at least one cell to ignite.");
            if (Validation.CheckCells(body.Cells, map) is { } cellError)
                return Validation.Problem("cells", cellError);

            lock (session.Gate)
            {
                var ignored = new List<CellRef>();
                foreach (var c in body.Cells)
                {
                    var cell = map.Cells[c.X, c.Y];
                    if (!cell.Fuel.IsBurnable || cell.HasBurned) { ignored.Add(c); continue; }
                    session.Simulation.FireEngine.Ignite(cell);
                }
                return Results.Ok(session.CaptureDelta(id, ignored.Count > 0 ? ignored.ToArray() : null));
            }
        }

        private static IResult Step(string id, StepRequest? body, ExpiringStore<SimulationSession> sims, IOptions<ApiOptions> options)
        {
            if (!sims.TryGet(id, out var session)) return Results.NotFound();
            int ticks = body?.Ticks ?? 1;
            int max = options.Value.MaxTicksPerStep;
            if (ticks < 1 || ticks > max)
                return Validation.Problem("ticks", $"Ticks must be between 1 and {max}.");

            lock (session.Gate)
            {
                for (int i = 0; i < ticks; i++)
                    session.Simulation.AdvanceTick();
                return Results.Ok(session.CaptureDelta(id));
            }
        }
    }
}
