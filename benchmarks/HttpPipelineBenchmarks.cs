using System.Net;
using System.Text;
using BenchmarkDotNet.Attributes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;

namespace MinimalApi.Endpoints.Benchmarks;

/// <summary>
/// Measures equivalent HTTP requests through the ASP.NET Core pipeline, without network transport.
/// </summary>
[MemoryDiagnoser]
[BenchmarkCategory("Http")]
[GroupBenchmarksBy(BenchmarkDotNet.Configs.BenchmarkLogicalGroupRule.ByCategory)]
[CategoriesColumn]
public class HttpPipelineBenchmarks
{
	WebApplication standard = null!;
	WebApplication generated = null!;
	HttpClient standardClient = null!;
	HttpClient generatedClient = null!;

	[GlobalSetup]
	public async Task Setup()
	{
		standard = StandardApi.Api.Create(["--environment", "Production"], Configure);
		generated = GeneratedApi.Api.Create(["--environment", "Production"], Configure);
		await standard.StartAsync();
		await generated.StartAsync();
		standardClient = standard.GetTestClient();
		generatedClient = generated.GetTestClient();

		foreach (HttpClient client in new[] { standardClient, generatedClient })
		{
			using HttpResponseMessage ping = await client.GetAsync("/ping");
			using HttpResponseMessage calculation = await Post(client);
			if (ping.StatusCode != HttpStatusCode.OK || calculation.StatusCode != HttpStatusCode.OK ||
				ping.Content.Headers.ContentType?.MediaType != "text/plain" ||
				calculation.Content.Headers.ContentType?.MediaType != "application/json" ||
				await ping.Content.ReadAsStringAsync() != "pong" ||
				await calculation.Content.ReadAsStringAsync() != """{"sum":42}""")
			{
				throw new InvalidOperationException("Unexpected response from benchmark API.");
			}
		}
	}

	static void Configure(WebApplicationBuilder builder)
	{
		builder.WebHost.UseTestServer();
		builder.Logging.ClearProviders();
	}

	[Benchmark(Baseline = true), BenchmarkCategory("GET")]
	public async Task Standard_Get()
	{
		using HttpResponseMessage response = await standardClient.GetAsync("/ping");
		response.EnsureSuccessStatusCode();
	}

	[Benchmark, BenchmarkCategory("GET")]
	public async Task Generated_Get()
	{
		using HttpResponseMessage response = await generatedClient.GetAsync("/ping");
		response.EnsureSuccessStatusCode();
	}

	[Benchmark(Baseline = true), BenchmarkCategory("POST")]
	public async Task Standard_Post()
	{
		using HttpResponseMessage response = await Post(standardClient);
		response.EnsureSuccessStatusCode();
	}

	[Benchmark, BenchmarkCategory("POST")]
	public async Task Generated_Post()
	{
		using HttpResponseMessage response = await Post(generatedClient);
		response.EnsureSuccessStatusCode();
	}

	static async Task<HttpResponseMessage> Post(HttpClient client)
	{
		using StringContent content = new("""{"left":20,"right":22}""", Encoding.UTF8, "application/json");
		return await client.PostAsync("/calculate", content);
	}

	[GlobalCleanup]
	public async Task Cleanup()
	{
		standardClient.Dispose();
		generatedClient.Dispose();
		await standard.DisposeAsync();
		await generated.DisposeAsync();
	}
}
