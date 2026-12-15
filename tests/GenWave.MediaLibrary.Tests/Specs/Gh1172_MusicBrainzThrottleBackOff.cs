// gh-#1172 — MusicBrainz answers 503 when throttled; the shared gate must back off, not re-send in 1 s.
//
// Fake-clock unit specs (the Story200 idiom): FakeTimeProvider only moves when the test advances it,
// so "the next request is still parked" is provable without sleeping.

using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.Time.Testing;
using GenWave.Core;
using GenWave.Core.Abstractions;
using GenWave.MediaLibrary.Options;
using GenWave.MediaLibrary.Tests.Fakes;
using GenWave.MediaLibrary.YearLookup;

namespace GenWave.MediaLibrary.Tests.Specs;

public static class FeatureMusicBrainzThrottleBackOff
{
    static readonly IAppVersion TestAppVersion = AppVersion.From("5.13.2+abc1234");

    static HttpResponseMessage Throttled(Action<HttpResponseMessage>? configure = null)
    {
        var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        configure?.Invoke(response);
        return response;
    }

    static HttpResponseMessage Empty() => new(HttpStatusCode.OK)
    {
        Content = new StringContent("""{ "recordings": [] }""", Encoding.UTF8, "application/json"),
    };

    sealed record Rig(FakeTimeProvider Time, MusicBrainzYearLookup Lookup, List<DateTimeOffset> RequestTimes);

    // First response is the throttle answer built by `first`; every later one is an empty 200.
    static Rig BuildRig(Func<HttpResponseMessage> first)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var requestTimes = new List<DateTimeOffset>();
        var handler = new FakeHttpMessageHandler((_, _) =>
        {
            requestTimes.Add(time.GetUtcNow());
            return Task.FromResult(requestTimes.Count == 1 ? first() : Empty());
        });
        var lookup = new MusicBrainzYearLookup(
            new HttpClient(handler),
            new FakeOptionsMonitor<YearLookupOptions>(new YearLookupOptions()),
            new MusicBrainzRateLimiter(time),
            TestAppVersion);
        return new Rig(time, lookup, requestTimes);
    }

    // Starts a second lookup, advances the clock to just short of `gap`, proves it is parked, then
    // advances the remainder and proves it went out exactly `gap` after the first request.
    static async Task AssertNextRequestWaits(Rig rig, TimeSpan gap)
    {
        var second = rig.Lookup.TryLookupAsync("Artist Two", "Song Two", null, CancellationToken.None);
        var justBefore = gap - TimeSpan.FromMilliseconds(1);
        rig.Time.Advance(justBefore);
        await Task.Yield();
        Assert.Single(rig.RequestTimes);

        rig.Time.Advance(TimeSpan.FromMilliseconds(1));
        await second;
        Assert.Equal(2, rig.RequestTimes.Count);
        Assert.Equal(rig.RequestTimes[0] + gap, rig.RequestTimes[1]);
    }

    public sealed class ScenarioSteadySpacing
    {
        [Fact]
        public void TheSteadySpacingIsOnePointOneSeconds() =>
            Assert.Equal(TimeSpan.FromSeconds(1.1), MusicBrainzRateLimiter.MinInterval);
    }

    public sealed class ScenarioAThrottleAnswerHoldsTheGateBack
    {
        [Fact]
        public async Task ARetryAfterInSecondsHoldsTheNextRequestForThatLong()
        {
            var rig = BuildRig(() => Throttled(r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7))));

            var year = await rig.Lookup.TryLookupAsync("Artist One", "Song One", null, CancellationToken.None);

            Assert.Null(year);
            Assert.True(rig.Lookup.LastCallFailed);
            Assert.True(rig.Lookup.LastCallThrottled);
            await AssertNextRequestWaits(rig, TimeSpan.FromSeconds(7));
            Assert.False(rig.Lookup.LastCallThrottled);
        }

        [Fact]
        public async Task ARetryAfterHttpDateHoldsTheNextRequestUntilThatInstant()
        {
            var rig = BuildRig(() => Throttled(r =>
                r.Headers.RetryAfter = new RetryConditionHeaderValue(new DateTimeOffset(2026, 1, 1, 0, 0, 5, TimeSpan.Zero))));

            await rig.Lookup.TryLookupAsync("Artist One", "Song One", null, CancellationToken.None);

            await AssertNextRequestWaits(rig, TimeSpan.FromSeconds(5));
        }

        [Fact]
        public async Task WithoutRetryAfterTheDefaultHoldApplies()
        {
            var rig = BuildRig(() => Throttled());

            await rig.Lookup.TryLookupAsync("Artist One", "Song One", null, CancellationToken.None);

            Assert.Equal(TimeSpan.FromSeconds(2), MusicBrainzRateLimiter.DefaultHoldOff);
            await AssertNextRequestWaits(rig, MusicBrainzRateLimiter.DefaultHoldOff);
        }

        [Fact]
        public async Task AHugeRetryAfterIsCapped()
        {
            var rig = BuildRig(() => Throttled(r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromHours(6))));

            await rig.Lookup.TryLookupAsync("Artist One", "Song One", null, CancellationToken.None);

            await AssertNextRequestWaits(rig, MusicBrainzRateLimiter.MaxHoldOff);
        }

        [Fact]
        public async Task AShortHoldNeverShortensTheSteadySpacing()
        {
            var rig = BuildRig(() => Throttled(r => r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero)));

            await rig.Lookup.TryLookupAsync("Artist One", "Song One", null, CancellationToken.None);

            await AssertNextRequestWaits(rig, MusicBrainzRateLimiter.MinInterval);
        }
    }

    public sealed class ScenarioARealFailureIsNotAThrottle
    {
        [Fact]
        public async Task ANon503ErrorFailsWithoutBeingThrottledOrHoldingTheGate()
        {
            var rig = BuildRig(() => new HttpResponseMessage(HttpStatusCode.InternalServerError));

            await rig.Lookup.TryLookupAsync("Artist One", "Song One", null, CancellationToken.None);

            Assert.True(rig.Lookup.LastCallFailed);
            Assert.False(rig.Lookup.LastCallThrottled);
            await AssertNextRequestWaits(rig, MusicBrainzRateLimiter.MinInterval);
        }
    }

    public sealed class ScenarioHoldsOnlyExtend
    {
        [Fact]
        public async Task AShorterHoldNeverShortensAnExistingOne()
        {
            var time = new FakeTimeProvider(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
            var limiter = new MusicBrainzRateLimiter(time);

            limiter.HoldOff(TimeSpan.FromSeconds(10));
            limiter.HoldOff(TimeSpan.FromSeconds(2));

            var wait = limiter.WaitTurnAsync(CancellationToken.None);
            time.Advance(TimeSpan.FromSeconds(10) - TimeSpan.FromMilliseconds(1));
            await Task.Yield();
            Assert.False(wait.IsCompleted);

            time.Advance(TimeSpan.FromMilliseconds(1));
            await wait;
        }
    }
}
