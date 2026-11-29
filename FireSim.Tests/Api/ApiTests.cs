using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FireSim.Api.Contracts;
using FireSim.Core.Enums;
using FireSim.Core.Models;
using Microsoft.AspNetCore.Mvc.Testing;

namespace FireSim.Tests.Api
{
    /// <summary>End-to-end tests through the HTTP pipeline. Uses synthetic terrain only: no network access.</summary>
    public class ApiTests : IClassFixture<WebApplicationFactory<Program>>
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            Converters = { new JsonStringEnumConverter() },
        };

        private readonly HttpClient _client;

        public ApiTests(WebApplicationFactory<Program> factory) => _client = factory.CreateClient();

        private async Task<GridResponse> CreateGrid(int w = 40, int h = 30, float cell = 30, double lat = 40.75, double lon = -4.03)
        {
            var response = await _client.PostAsJsonAsync("/api/grids",
                new CreateGridRequest(lat, lon, w, h, cell, TerrainSource.Synthetic), Json);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<GridResponse>(Json))!;
        }

        private static int FindCell(GridResponse grid, Func<FuelDefinition, bool> predicate) =>
            Array.FindIndex(grid.Fuel, f => predicate(FuelCatalog.Get(grid.FuelLegend[f])));

        private static CellRef ToCell(GridResponse grid, int index) => new(index % grid.Width, index / grid.Width);

        private async Task<SimulationResponse> CreateSimulation(GridResponse grid, params CellRef[] ignitions)
        {
            var response = await _client.PostAsJsonAsync("/api/simulations",
                new CreateSimulationRequest(grid.Id, new WeatherDto(270, 15, 30, 20), ignitions), Json);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<SimulationResponse>(Json))!;
        }

        private async Task<FrameDeltaResponse> Step(string simId, int ticks)
        {
            var response = await _client.PostAsJsonAsync($"/api/simulations/{simId}/step", new StepRequest(ticks), Json);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<FrameDeltaResponse>(Json))!;
        }

        [Fact]
        public async Task Health_and_fuels()
        {
            Assert.Equal(HttpStatusCode.OK, (await _client.GetAsync("/api/health")).StatusCode);

            var fuels = await _client.GetFromJsonAsync<FuelDto[]>("/api/fuels", Json);
            var rock = Assert.Single(fuels!, f => f.Id == "rock");
            Assert.False(rock.Burnable);
            Assert.Null(rock.IgnitionThreshold);
            Assert.Matches("^#[0-9a-f]{6}$", rock.Color);
            Assert.Equal("#", rock.Symbol); // the console character, for the web's ASCII mode
            Assert.Contains(fuels!, f => f.Id == "grass" && f.Burnable && f.IgnitionThreshold > 0);
            Assert.All(fuels!, f => Assert.Equal(1, f.Symbol.Length));
        }

        [Fact]
        public async Task Create_and_get_grid()
        {
            var grid = await CreateGrid(40, 30, 30);

            Assert.Equal(40 * 30, grid.Heights.Length);
            Assert.Equal(40 * 30, grid.Fuel.Length);
            Assert.All(grid.Fuel, f => Assert.InRange(f, 0, grid.FuelLegend.Length - 1));
            Assert.True(grid.MaxHeight > grid.MinHeight);
            Assert.True(grid.Bounds.NorthWest.Latitude > grid.Bounds.SouthWest.Latitude);
            Assert.True(grid.Bounds.NorthEast.Longitude > grid.Bounds.NorthWest.Longitude);
            Assert.Equal(3, grid.Resolution.LandCoverSamplesPerAxis);
            Assert.NotEmpty(grid.Attribution);

            var again = await _client.GetFromJsonAsync<GridResponse>($"/api/grids/{grid.Id}", Json);
            Assert.Equal(grid.Heights, again!.Heights);
        }

        [Theory]
        [InlineData(95, 0, 10, 10, 30)]
        [InlineData(40, -4, 0, 10, 30)]
        [InlineData(40, -4, 10, 10, -1)]
        public async Task Invalid_grid_requests_are_400(double lat, double lon, int w, int h, float cell)
        {
            var response = await _client.PostAsJsonAsync("/api/grids",
                new CreateGridRequest(lat, lon, w, h, cell, TerrainSource.Synthetic), Json);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Contains("errors", await response.Content.ReadAsStringAsync());
        }

        [Fact]
        public async Task Unknown_ids_are_rejected()
        {
            Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/grids/nope")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync("/api/simulations/nope")).StatusCode);

            var response = await _client.PostAsJsonAsync("/api/simulations", new CreateSimulationRequest("nope"), Json);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        [Fact]
        public async Task Deltas_applied_client_side_match_the_full_snapshot()
        {
            var grid = await CreateGrid(40, 30, 30);
            int start = FindCell(grid, f => f.IsBurnable);
            var sim = await CreateSimulation(grid, ToCell(grid, start));

            Assert.Equal(0, sim.Tick);
            Assert.Equal((int)FireState.Burning, sim.Frame.States[start]);
            Assert.Equal(Enum.GetNames<FireState>(), sim.FireStates);

            int[] states = sim.Frame.States;
            float[] heat = sim.Frame.Heat;
            float[] moisture = sim.Frame.Moisture;
            float[] initialMoisture = (float[])moisture.Clone();
            Assert.Equal(states.Length, moisture.Length);
            Assert.All(moisture, m => Assert.InRange(m, 0f, 1f));
            long tick = 0;

            foreach (int ticks in new[] { 1, 3, 5, 10 })
            {
                var delta = await Step(sim.Id, ticks);
                Assert.Equal(tick, delta.FromTick);
                Assert.Equal(tick + ticks, delta.Tick);
                tick = delta.Tick;

                for (int k = 0; k < delta.Indices.Length; k++)
                {
                    states[delta.Indices[k]] = delta.States[k];
                    heat[delta.Indices[k]] = delta.Heat[k];
                    moisture[delta.Indices[k]] = delta.Moisture[k];
                }
                Assert.Equal(delta.Indices.Length, delta.Moisture.Length);
            }

            var snapshot = await _client.GetFromJsonAsync<SimulationResponse>($"/api/simulations/{sim.Id}", Json);
            Assert.Equal(tick, snapshot!.Tick);
            Assert.Equal(snapshot.Frame.States, states);
            for (int i = 0; i < heat.Length; i++)
            {
                Assert.True(MathF.Abs(snapshot.Frame.Heat[i] - heat[i]) < 0.05f + 1e-4f, $"heat mismatch at {i}");
                Assert.True(MathF.Abs(snapshot.Frame.Moisture[i] - moisture[i]) < 0.005f + 1e-4f, $"moisture mismatch at {i}");
            }

            // Fire pre-dries the unburnt fuel it heats, so some cells must now be drier than at the start.
            Assert.Contains(Enumerable.Range(0, heat.Length), i => snapshot.Frame.Moisture[i] < initialMoisture[i] - 0.005f);

            Assert.True(snapshot.Stats.Burned + snapshot.Stats.Burning > 1, "fire should have spread");
            Assert.Equal(19 * 60, snapshot.ElapsedSeconds);
        }

        [Fact]
        public async Task Ignitions_report_unburnable_cells_and_reject_out_of_grid()
        {
            var grid = await CreateGrid(60, 60, 100);
            int burnable = FindCell(grid, f => f.IsBurnable);
            int unburnable = FindCell(grid, f => !f.IsBurnable);
            Assert.True(unburnable >= 0, "synthetic test area should contain water or bare ground");

            var sim = await CreateSimulation(grid);
            Assert.Equal(0, sim.Stats.Burning);

            var response = await _client.PostAsJsonAsync($"/api/simulations/{sim.Id}/ignitions",
                new IgniteRequest([ToCell(grid, burnable), ToCell(grid, unburnable)]), Json);
            var delta = (await response.Content.ReadFromJsonAsync<FrameDeltaResponse>(Json))!;

            Assert.Equal(1, delta.Stats.Burning);
            Assert.True(delta.FireActive);
            Assert.Equal(ToCell(grid, unburnable), Assert.Single(delta.Ignored!));
            Assert.Contains(burnable, delta.Indices);

            var outside = await _client.PostAsJsonAsync($"/api/simulations/{sim.Id}/ignitions",
                new IgniteRequest([new CellRef(60, 0)]), Json);
            Assert.Equal(HttpStatusCode.BadRequest, outside.StatusCode);
        }

        [Fact]
        public async Task Step_limits_and_default_body()
        {
            var grid = await CreateGrid(10, 10, 30);
            var sim = await CreateSimulation(grid);

            var tooMany = await _client.PostAsJsonAsync($"/api/simulations/{sim.Id}/step", new StepRequest(1000), Json);
            Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);

            var noBody = await _client.PostAsync($"/api/simulations/{sim.Id}/step", null);
            Assert.Equal(HttpStatusCode.OK, noBody.StatusCode);
            var delta = await noBody.Content.ReadFromJsonAsync<FrameDeltaResponse>(Json);
            Assert.Equal(1, delta!.Tick);
            Assert.False(delta.FireActive);
        }

        [Fact]
        public async Task Invalid_weather_is_400_and_delete_removes_simulation()
        {
            var grid = await CreateGrid(10, 10, 30);
            var bad = await _client.PostAsJsonAsync("/api/simulations",
                new CreateSimulationRequest(grid.Id, new WeatherDto(HumidityPercent: 150)), Json);
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);

            var sim = await CreateSimulation(grid);
            Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync($"/api/simulations/{sim.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/simulations/{sim.Id}")).StatusCode);
        }
    }
}
