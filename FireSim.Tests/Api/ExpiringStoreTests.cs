using FireSim.Api.Services;
using FireSim.Core.Services;

namespace FireSim.Tests.Api
{
    public class ExpiringStoreTests
    {
        private sealed class ManualClock : TimeProvider
        {
            public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            public override DateTimeOffset GetUtcNow() => Now;
        }

        [Fact]
        public void Entries_expire_after_idle_timeout_and_use_refreshes_them()
        {
            var clock = new ManualClock();
            var store = new ExpiringStore<string>(TimeSpan.FromMinutes(10), 10, clock);
            string a = store.Add("a");
            string b = store.Add("b");

            clock.Now += TimeSpan.FromMinutes(8);
            Assert.True(store.TryGet(a, out _)); // refresh a

            clock.Now += TimeSpan.FromMinutes(5);
            Assert.True(store.TryGet(a, out var value));
            Assert.Equal("a", value);
            Assert.False(store.TryGet(b, out _)); // 13 min idle
        }

        [Fact]
        public void Least_recently_used_is_evicted_at_capacity()
        {
            var clock = new ManualClock();
            var store = new ExpiringStore<string>(TimeSpan.FromHours(1), 2, clock);
            string a = store.Add("a");
            clock.Now += TimeSpan.FromSeconds(1);
            string b = store.Add("b");
            clock.Now += TimeSpan.FromSeconds(1);
            store.TryGet(a, out _); // b is now the least recently used
            clock.Now += TimeSpan.FromSeconds(1);
            string c = store.Add("c");

            Assert.True(store.TryGet(a, out _));
            Assert.False(store.TryGet(b, out _));
            Assert.True(store.TryGet(c, out _));
            Assert.Equal(2, store.Count);
        }

        [Theory]
        [InlineData(270, 0)]   // from west: blows toward +x (east)
        [InlineData(0, 90)]    // from north: blows toward +y (south, down the grid)
        [InlineData(90, 180)]  // from east: blows toward -x
        [InlineData(180, 270)] // from south: blows toward -y
        [InlineData(-90, 0)]
        [InlineData(630, 0)]
        public void Meteorological_wind_converts_to_engine_degrees(float from, float engine)
        {
            Assert.Equal(engine, WindCalculator.FromMeteorologicalDegrees(from), 3);
        }
    }
}
