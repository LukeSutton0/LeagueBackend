using System.Net;
using System.Threading.RateLimiting;

namespace League_Backend.Helpers
{
    /// <summary>
    /// App-wide throttle for Riot API calls. Defaults match a development key
    /// (20 requests / 1s and 100 requests / 2min); override with Riot:RateLimit:* in config.
    /// </summary>
    public sealed class RiotRateLimiter : IDisposable
    {
        private readonly RateLimiter _shortWindow;
        private readonly RateLimiter _longWindow;

        public RiotRateLimiter(IConfiguration config)
        {
            int perSecond = config.GetValue("Riot:RateLimit:PerSecond", 20);
            int perTwoMinutes = config.GetValue("Riot:RateLimit:PerTwoMinutes", 100);

            _shortWindow = new FixedWindowRateLimiter(new FixedWindowRateLimiterOptions
            {
                PermitLimit = perSecond,
                Window = TimeSpan.FromSeconds(1),
                QueueLimit = int.MaxValue,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                AutoReplenishment = true
            });
            _longWindow = new SlidingWindowRateLimiter(new SlidingWindowRateLimiterOptions
            {
                PermitLimit = perTwoMinutes,
                Window = TimeSpan.FromMinutes(2),
                SegmentsPerWindow = 12,
                QueueLimit = int.MaxValue,
                QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
                AutoReplenishment = true
            });
        }

        public async Task WaitAsync(CancellationToken cancellationToken)
        {
            using RateLimitLease longLease = await _longWindow.AcquireAsync(1, cancellationToken);
            using RateLimitLease shortLease = await _shortWindow.AcquireAsync(1, cancellationToken);
        }

        public void Dispose()
        {
            _shortWindow.Dispose();
            _longWindow.Dispose();
        }
    }

    /// <summary>
    /// Waits for a rate-limit permit before each Riot call and retries on 429 using Retry-After.
    /// </summary>
    public sealed class RiotRateLimitHandler(RiotRateLimiter limiter, ILogger<RiotRateLimitHandler> logger) : DelegatingHandler
    {
        private const int MaxRetries = 3;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            for (int attempt = 0; ; attempt++)
            {
                await limiter.WaitAsync(cancellationToken);
                HttpResponseMessage response = await base.SendAsync(request, cancellationToken);
                if (response.StatusCode != HttpStatusCode.TooManyRequests || attempt >= MaxRetries)
                {
                    return response;
                }

                TimeSpan delay = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(10);
                logger.LogWarning("Riot API rate limited {Url}; retrying in {Delay}s", request.RequestUri, delay.TotalSeconds);
                response.Dispose();
                await Task.Delay(delay, cancellationToken);
            }
        }
    }
}
