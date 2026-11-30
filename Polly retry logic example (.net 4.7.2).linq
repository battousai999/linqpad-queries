<Query Kind="Program">
  <Reference>&lt;RuntimeDirectory&gt;\System.Net.Http.dll</Reference>
  <NuGetReference>Polly</NuGetReference>
  <Namespace>System.Net.Http</Namespace>
  <Namespace>Polly</Namespace>
  <Namespace>Polly.Retry</Namespace>
  <Namespace>System.Threading.Tasks</Namespace>
  <Namespace>System.Net</Namespace>
</Query>

async Task Main()
{
	var client = new HttpClient(new PollyRetryHandler())
	{
		BaseAddress = new Uri("https://unorderly-treponemal-tyler.ngrok-free.dev"),
		Timeout = TimeSpan.FromSeconds(300)
	};
	
	var response = await client.GetAsync("/login.aspx");
	
	new 
	{
		response.StatusCode,
		response.ReasonPhrase,
		response.IsSuccessStatusCode,
		Headers = response.Headers.Concat(response.Content.Headers),
		Body = await response.Content.ReadAsStringAsync()
	}.Dump(1);
}

// Define other methods and classes here
public class PollyRetryHandler : DelegatingHandler
{
	private readonly ResiliencePipeline<HttpResponseMessage> _pipeline;

	public PollyRetryHandler(HttpMessageHandler innerHandler = null)
		: base(innerHandler ?? new HttpClientHandler())
	{
		_pipeline = new ResiliencePipelineBuilder<HttpResponseMessage>()
			.AddRetry(new RetryStrategyOptions<HttpResponseMessage>
			{
				MaxRetryAttempts = 10,
				Delay = TimeSpan.FromSeconds(1),
				BackoffType = DelayBackoffType.Exponential,
				UseJitter = true,	
				OnRetry = context =>
				{
					Console.WriteLine();
					Console.WriteLine("Within OnRetry:");
					context.Dump(0);
					
					return new ValueTask();
				},
				ShouldHandle = new PredicateBuilder<HttpResponseMessage>()
					.Handle<HttpRequestException>()
					.Handle<TaskCanceledException>() // Handles request timeouts
					.HandleResult(response =>
						response.StatusCode == HttpStatusCode.RequestTimeout ||      // 408
						response.StatusCode == HttpStatusCode.NotFound ||			 // 404 - Added for this test but not normally used for retries
						response.StatusCode == (HttpStatusCode)429 ||                // Too Many Requests
						(int)response.StatusCode >= 500),                            // 5xx Server Errors
																					 
				// Read Retry-After header when present; otherwise return null for default backoff
				DelayGenerator = args =>
				{
					var retryAfter = args.Outcome.Result?.Headers?.RetryAfter;
					if (retryAfter != null)
					{
						if (retryAfter.Delta.HasValue)
						{
							return new ValueTask<TimeSpan?>(retryAfter.Delta.Value);
						}

						if (retryAfter.Date.HasValue)
						{
							var delay = retryAfter.Date.Value - DateTimeOffset.UtcNow;
							return new ValueTask<TimeSpan?>(delay > TimeSpan.Zero ? delay : TimeSpan.Zero);
						}
					}

					return new ValueTask<TimeSpan?>((TimeSpan?)null);
				}
			})
			.Build();
	}

	protected override async Task<HttpResponseMessage> SendAsync(
		HttpRequestMessage request,
		CancellationToken cancellationToken)
	{
		return await _pipeline.ExecuteAsync(
			async token => await base.SendAsync(request, token).ConfigureAwait(false),
			cancellationToken).ConfigureAwait(false);
	}
}