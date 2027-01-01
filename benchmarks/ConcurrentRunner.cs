using System.Diagnostics;
using System.Globalization;

namespace MinimalApi.Endpoints.Benchmarks;

// TestServer throughput under bounded concurrency. Keep this separate from sequential latency.
static class ConcurrentRunner
{
	public static async Task Run(string path)
	{
		using StreamWriter output = new(path);
		await output.WriteLineAsync("| Scenario | Concurrent requests | Source generator (req/s) | Standard Minimal (req/s) |");
		await output.WriteLineAsync("|---|---:|---:|---:|");
		foreach (var scenario in Enum.GetValues<HttpPipelineBenchmarks.Scenario>())
		{
			var fixture = new HttpPipelineBenchmarks { Case = scenario };
			await fixture.Setup();
			try
			{
				foreach (int concurrency in new[] { 100, 1000 })
				{
					await Measure(fixture.Standard, concurrency);
					await Measure(fixture.SourceGenerator, concurrency);
					List<double> generated = [], standard = [];
					for (int round = 0; round < 4; round++)
					{
						if (round % 2 == 0) standard.Add(await Measure(fixture.Standard, concurrency));
						generated.Add(await Measure(fixture.SourceGenerator, concurrency));
						if (round % 2 != 0) standard.Add(await Measure(fixture.Standard, concurrency));
					}
					await output.WriteLineAsync($"| {scenario} | {concurrency} | {Median(generated)} | {Median(standard)} |");
				}
			}
			finally { await fixture.Cleanup(); }
		}
	}

	static string Median(List<double> values)
	{
		values.Sort();
		return ((values[1] + values[2]) / 2).ToString("N0", CultureInfo.InvariantCulture);
	}

	static async Task<double> Measure(Func<Task> send, int concurrency)
	{
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		long start = 0;
		async Task<int> Worker()
		{
			await gate.Task;
			int completed = 0;
			do
			{
				await send();
				completed++;
			} while (Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(1));
			return completed;
		}

		Task<int>[] workers = [.. Enumerable.Range(0, concurrency).Select(_ => Worker())];
		start = Stopwatch.GetTimestamp();
		gate.SetResult();
		int[] counts = await Task.WhenAll(workers);
		return counts.Sum() / Stopwatch.GetElapsedTime(start).TotalSeconds;
	}
}
